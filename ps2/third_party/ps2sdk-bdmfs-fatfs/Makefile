# ps2sdk's FAT driver for USB sticks (bdmfs_fatfs) with FatFs, built as loadout-fatfs.irx in place of ps2sdk's
# bdmfs_fatfs.irx. The sources in src/ are ps2sdk's, and those in src/fatfs/ FatFs's as ps2sdk builds it, with changes
# marked "Loadout:" (the free room and the stick's mark, names as UTF-8, and the driver's errors; see README.md). The
# switches are those of ps2sdk's own bdmfs_fatfs.irx.

IOP_BIN = loadout-fatfs.irx
IOP_SRC_DIR = src/
IOP_OBJS_DIR = obj/
IOP_OBJS = main.o imports.o fs_driver.o loadout_room.o diskio.o ff.o ffsystem.o ffunicode.o

IOP_INCS += -Isrc -Isrc/include -Isrc/fatfs/include -Iinclude
IOP_LIBS += -lgcc

all: $(IOP_BIN)

clean:
	rm -rf $(IOP_BIN) $(IOP_BIN_ELF) $(IOP_BIN_STRIPPED_ELF) $(IOP_OBJS_DIR)

include $(PS2SDK)/samples/Makefile.pref
include $(PS2SDK)/samples/Makefile.iopglobal

# FatFs's sources, in a folder of their own.
$(IOP_OBJS_DIR)%.o: src/fatfs/%.c
	$(DIR_GUARD)
	$(IOP_C_COMPILE) -c $< -o $@
