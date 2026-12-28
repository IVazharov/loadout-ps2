# ps2sdk's APA hard disk driver, built as loadout-hdd.irx. The sources in src/
# are ps2sdk's, with changes marked "Loadout:" (the journal replayed at start
# and kept when that fails, unless only its index doesn't read and the list is
# whole, a journal that can't be cleared, PR #976's guard, how it removes a partition and reads
# a damaged list, the repair of a list that lost its end or an entry, and the last switch below; see README.md). These switches
# differ from ps2sdk's ps2hdd.irx:
#   APA_SUPPORT_HDL                 accepts the HDL partition type (0x1337) when creating a partition
#   APA_SUPPORT_IOCTL_GETPARTSTART  answers HIOCGETPARTSTART with a part's first sector on the disk
#   APA_STAT_RETURN_PART_LBA        a listing tells each entry's first sector (private_5), as ps2sdk's OSD version does
#   APA_LOADOUT_NO_RAW_WRITES       answers HDIOC_WRITESECTOR and HDIOC_SETOSDMBR with -EPERM
# Loadout Bay needs the first two to install games the way HDLGameInstaller lays them out.
# It needs the third to see a hole in the partition list, and so where the list ends.
# The last makes sure it never writes raw sectors or the MBR's entry for the boot program.

IOP_BIN = loadout-hdd.irx
IOP_SRC_DIR = src/
IOP_OBJS_DIR = obj/
IOP_OBJS = hdd_fio.o hdd_blkio.o hdd.o imports.o password.o misc.o cache.o apa.o journal.o free.o loadout_list.o

IOP_INCS += -Isrc -Iinclude
IOP_CFLAGS += -DIOMANX_OLD_NAME_COMPATIBILITY=0 -DIOMANX_OLD_NAME_ADDDELDRV=0
IOP_CFLAGS += -DAPA_USE_DEV9 -DAPA_USE_ATAD
IOP_CFLAGS += -DAPA_SUPPORT_HDL -DAPA_SUPPORT_IOCTL_GETPARTSTART -DAPA_STAT_RETURN_PART_LBA
IOP_CFLAGS += -DAPA_LOADOUT_NO_RAW_WRITES

all: $(IOP_BIN)

clean:
	rm -rf $(IOP_BIN) $(IOP_BIN_ELF) $(IOP_BIN_STRIPPED_ELF) $(IOP_OBJS_DIR)

include $(PS2SDK)/samples/Makefile.pref
include $(PS2SDK)/samples/Makefile.iopglobal
