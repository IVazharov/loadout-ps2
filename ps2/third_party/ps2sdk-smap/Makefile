# ps2sdk's SMAP network adapter driver, built as loadout-smap.irx. The sources in src/ and include/ are ps2sdk's, with one
# change marked "Loadout:" in src/smap.c (the Tx FIFO refilled at every event; see README.md). The switches are those of
# ps2sdk's own smap.irx: for netman, lwIP with DHCP, and receiving several frames by polling.

IOP_BIN = loadout-smap.irx
IOP_SRC_DIR = src/
IOP_OBJS_DIR = obj/
IOP_OBJS = exports.o main.o smap.o xfer.o ipstack.o imports.o

IOP_INCS += -Isrc/include -Iinclude
IOP_CFLAGS += -mno-check-zero-division
IOP_CFLAGS += -DLWIP_DHCP=1 -DBUILDING_SMAP_NETMAN=1 -DSMAP_RX_PACKETS_POLLING_MODE=1

all: $(IOP_BIN)

clean:
	rm -rf $(IOP_BIN) $(IOP_BIN_ELF) $(IOP_BIN_STRIPPED_ELF) $(IOP_OBJS_DIR)

include $(PS2SDK)/samples/Makefile.pref
include $(PS2SDK)/samples/Makefile.iopglobal
