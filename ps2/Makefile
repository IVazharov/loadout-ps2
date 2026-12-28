# Loadout Bay, the PS2 side of Loadout. Builds with the ps2dev toolchain.
# The version is the whole of ../VERSION, shared with Loadout: major.minor.patch for a release, with a
# -dev.N suffix between releases (CONTRIBUTING.md).

VERSION ?= $(strip $(shell tr -d '\r' < ../VERSION))

# IOP modules from ps2sdk, embedded in the ELF: file I/O, USB storage, network, hard disk, and PFS. The USB stick's FAT
# driver, the hard disk's and the network adapter's are built here from ps2sdk's sources (third_party/).
IRX = iomanX fileXio bdm usbd usbmass_bd ps2dev9 netman ps2atad ps2fs
IRX_DIR = $(PS2SDK)/iop/irx

# The hard disk driver is ps2sdk's, built here with HDLoader partition support (see its README).
HDD_DIR = third_party/ps2sdk-apa

# The USB stick's FAT driver is ps2sdk's with FatFs, built here with names in UTF-8, a call for the stick's free room and
# its mark, and the driver's errors told (see its README).
FAT_DIR = third_party/ps2sdk-bdmfs-fatfs

# The network adapter's driver is ps2sdk's, built here so that it sends every frame of a reply at once in PCSX2 too (see its README).
SMAP_DIR = third_party/ps2sdk-smap

# The EE side of ps2sdk's network manager, built here with whole-cache-line receive buffers (see its README).
NETMAN_DIR = third_party/ps2sdk-netman
NETMAN_OBJS = $(NETMAN_DIR)/src/netman.o $(NETMAN_DIR)/src/rpc_client.o $(NETMAN_DIR)/src/rpc_server.o

# ps2sdk's ELF loader 2 starts a new Loadout Bay from memory; its buffer functions are declared here (see its README).
ELF_LOADER_DIR = third_party/ps2sdk-elf-loader2

EE_BIN = loadout-bay.elf
EE_OBJS = src/main.o src/bench.o src/browse.o src/config.o src/control.o src/discovery.o src/disk.o src/files.o src/games.o src/guard.o src/install.o src/jail.o src/launchers.o src/layout.o src/look.o src/modules.o src/paths.o src/setup.o src/sha256.o src/status_copy.o src/font_data.o src/gfx.o src/netscreen.o src/oplio.o src/opljob.o src/oplmove.o src/oplrec.o src/pad.o src/parts.o src/ui.o src/widgets.o src/upgrade.o src/waitsema.o src/wire.o src/work.o $(NETMAN_OBJS) $(IRX:%=build/%_irx.o) build/loadout_fatfs_irx.o build/loadout_hdd_irx.o build/loadout_smap_irx.o
EE_LIBS = -lgskit -ldmakit -lpad -lpatches -lfileXio -lps2ip -lelf-loader2 -lmc -lcdvd -lm
EE_CFLAGS += -Wall -Wextra -Werror -DLOADOUT_VERSION=\"$(VERSION)\"
# For a test only: a Loadout Bay that waits so many seconds after OPL's switch, to have the PS2 switched off there.
ifneq ($(HOLD_AFTER_SWITCH),)
EE_CFLAGS += -DOPLMOVE_HOLD_AFTER_SWITCH=$(HOLD_AFTER_SWITCH)
endif
EE_INCS += -I$(NETMAN_DIR)/src/include -I$(ELF_LOADER_DIR) -I$(GSKIT)/include -I$(FAT_DIR)/include -I$(HDD_DIR)/include
EE_LDFLAGS += -L$(GSKIT)/lib

all: $(EE_BIN)
	@# The wait of HOLD_AFTER_SWITCH is in no other build.
	@if [ -z "$(HOLD_AFTER_SWITCH)" ] && grep -aq OPLMOVE_HOLD_AFTER_SWITCH $(EE_BIN); then echo "$(EE_BIN) is a test build: make clean first"; exit 1; fi
	@# lwIP waits with waitsema.c's WaitSemaEx, not with ps2sdk's, which can take another thread's alarm away. An ELF with that one goes, or a
	@# build of Loadout would take it.
	@if ! grep -aq waitsema_limit_reached $(EE_BIN) || grep -aq WaitSemaEx_callback $(EE_BIN); then \
		echo "error: $(EE_BIN) holds ps2sdk's WaitSemaEx in place of src/waitsema.c's"; rm -f $(EE_BIN); exit 1; fi

build/%_irx.c: $(IRX_DIR)/%.irx
	@mkdir -p build
	bin2c $< $@ $*_irx

$(FAT_DIR)/loadout-fatfs.irx: $(wildcard $(FAT_DIR)/src/* $(FAT_DIR)/src/include/* $(FAT_DIR)/src/fatfs/* $(FAT_DIR)/src/fatfs/include/* $(FAT_DIR)/include/*) $(FAT_DIR)/Makefile
	$(MAKE) -C $(FAT_DIR)

build/loadout_fatfs_irx.c: $(FAT_DIR)/loadout-fatfs.irx
	@mkdir -p build
	bin2c $< $@ loadout_fatfs_irx

$(HDD_DIR)/loadout-hdd.irx: $(wildcard $(HDD_DIR)/src/* $(HDD_DIR)/include/*) $(HDD_DIR)/Makefile
	$(MAKE) -C $(HDD_DIR)

build/loadout_hdd_irx.c: $(HDD_DIR)/loadout-hdd.irx
	@mkdir -p build
	bin2c $< $@ loadout_hdd_irx

$(SMAP_DIR)/loadout-smap.irx: $(wildcard $(SMAP_DIR)/src/* $(SMAP_DIR)/src/include/* $(SMAP_DIR)/include/*) $(SMAP_DIR)/Makefile
	$(MAKE) -C $(SMAP_DIR)

build/loadout_smap_irx.c: $(SMAP_DIR)/loadout-smap.irx
	@mkdir -p build
	bin2c $< $@ loadout_smap_irx

clean:
	rm -rf $(EE_BIN) $(EE_OBJS) build
	$(MAKE) -C $(FAT_DIR) clean
	$(MAKE) -C $(HDD_DIR) clean
	$(MAKE) -C $(SMAP_DIR) clean

# Tests of the code that runs without a PS2, built for this computer with its own C compiler.
APA_TEST = -Itests/include -I$(HDD_DIR)/src -I$(HDD_DIR)/include -idirafter $(PS2SDK)/iop/include -idirafter $(PS2SDK)/common/include \
	-DAPA_OPT_H=\"apa-opt.h\" -DAPA_SUPPORT_HDL -DAPA_SUPPORT_IOCTL_GETPARTSTART -DAPA_STAT_RETURN_PART_LBA -DAPA_LOADOUT_NO_RAW_WRITES -DAPA_USE_ATAD \
	-DMODULE_RESIDENT_END=0 -DMODULE_NO_RESIDENT_END=1
# The same for the stick's driver.
FAT_TEST = -Itests/include -I$(FAT_DIR)/src/include -I$(FAT_DIR)/src/fatfs/include -I$(FAT_DIR)/include -idirafter $(PS2SDK)/iop/include \
	-idirafter $(PS2SDK)/common/include -include tamtypes.h -include iop_fcntl.h -Diop_device_t=iomanX_iop_device_t -Diop_device_ops_t=iomanX_iop_device_ops_t \
	-Diop_file_t=iomanX_iop_file_t -DAddDrv=iomanX_AddDrv -DDelDrv=iomanX_DelDrv

test:
	@mkdir -p build/test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(FAT_DIR)/src/fatfs/include -o build/test/config_test tests/config_test.c src/config.c $(FAT_DIR)/src/fatfs/ffunicode.c
	./build/test/config_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(FAT_DIR)/src/fatfs/include -o build/test/guard_test tests/guard_test.c src/guard.c $(FAT_DIR)/src/fatfs/ffunicode.c
	./build/test/guard_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/launchers_test tests/launchers_test.c src/launchers.c src/guard.c src/config.c
	./build/test/launchers_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/sha256_test tests/sha256_test.c src/sha256.c
	./build/test/sha256_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/jail_test tests/jail_test.c src/jail.c
	./build/test/jail_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(HDD_DIR)/include -I$(FAT_DIR)/include -o build/test/setup_test tests/setup_test.c src/setup.c src/launchers.c src/parts.c src/jail.c src/paths.c src/guard.c src/config.c
	./build/test/setup_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/paths_test tests/paths_test.c src/paths.c src/guard.c src/config.c
	./build/test/paths_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(HDD_DIR)/include -o build/test/browse_test tests/browse_test.c src/browse.c src/parts.c src/jail.c src/paths.c src/guard.c src/config.c
	./build/test/browse_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/files_test tests/files_test.c src/files.c
	./build/test/files_test
	@# files.c's own part for the console, over a PFS in memory that keeps its first error (ps2sdk's headers, none of its code).
	cc -Wall -Wextra -Werror -Wno-cpp -D_EE -include sys/select.h -Itests/include -Isrc -idirafter $(PS2SDK)/ee/include -idirafter $(PS2SDK)/common/include \
		-o build/test/mount_test tests/mount_test.c src/files.c
	./build/test/mount_test
	@# The console's own part of paths.c, files.c, browse.c and upgrade.c, over a partition, a stick and memory cards in memory; what the
	@# test calls none of stays unresolved.
	cc -Wall -Wextra -Werror -Wno-cpp -D_EE -include sys/select.h -Itests/include -Isrc -I$(HDD_DIR)/include -I$(FAT_DIR)/include -I$(ELF_LOADER_DIR) \
		-idirafter $(PS2SDK)/ee/include -idirafter $(PS2SDK)/common/include -no-pie -Wl,--unresolved-symbols=ignore-all \
		-Wl,--wrap=open,--wrap=close,--wrap=read,--wrap=write,--wrap=remove,--wrap=rename -o build/test/console_test \
		tests/console_test.c src/paths.c src/files.c src/browse.c src/upgrade.c src/guard.c src/config.c src/modules.c
	./build/test/console_test
	@# What a cut change of OPL's partition holds: the same files over the job's own, on a hard disk in memory.
	cc -Wall -Wextra -Werror -Wno-cpp -D_EE -include sys/select.h -Itests/include -Isrc -I$(HDD_DIR)/include -I$(FAT_DIR)/include -I$(ELF_LOADER_DIR) \
		-idirafter $(PS2SDK)/ee/include -idirafter $(PS2SDK)/common/include -no-pie -Wl,--unresolved-symbols=ignore-all \
		-Wl,--wrap=open,--wrap=close,--wrap=read,--wrap=write,--wrap=remove,--wrap=rename,--wrap=fopen -o build/test/hold_test \
		tests/hold_test.c src/paths.c src/files.c src/upgrade.c src/oplio.c src/oplmove.c src/oplrec.c src/parts.c src/jail.c src/guard.c src/config.c src/modules.c \
		src/font_data.c -lm
	./build/test/hold_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(HDD_DIR)/include -o build/test/games_test tests/games_test.c src/games.c src/parts.c src/jail.c src/paths.c src/guard.c src/config.c
	./build/test/games_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -I$(HDD_DIR)/include -o build/test/parts_test tests/parts_test.c src/parts.c src/jail.c src/paths.c src/guard.c src/config.c
	./build/test/parts_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/modules_test tests/modules_test.c src/modules.c
	./build/test/modules_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/upgrade_test tests/upgrade_test.c src/upgrade.c src/config.c src/modules.c
	./build/test/upgrade_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/work_test tests/work_test.c src/work.c
	./build/test/work_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/oplrec_test tests/oplrec_test.c src/oplrec.c src/config.c
	./build/test/oplrec_test
	cc -Wall -Wextra -Werror -O1 -Itests/include -Isrc -I$(HDD_DIR)/include -o build/test/oplmove_test tests/oplmove_test.c src/oplmove.c src/oplrec.c src/guard.c src/config.c
	./build/test/oplmove_test
	cc -Wall -Wextra -Werror -O1 -Itests/include -Isrc -I$(HDD_DIR)/include -o build/test/opljob_test tests/opljob_test.c src/opljob.c src/oplmove.c src/oplrec.c src/parts.c src/jail.c src/paths.c src/guard.c src/config.c
	./build/test/opljob_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/look_test tests/look_test.c src/look.c src/status_copy.c src/font_data.c
	./build/test/look_test
	@# The screens themselves, what they draw with left out.
	cc -Wall -Wextra -Werror -Wno-format-truncation -Itests/include -Isrc -idirafter $(PS2SDK)/ee/include -DLOADOUT_VERSION=\"$(VERSION)\" -Wl,--wrap=widget_icon -o build/test/screen_test tests/screen_test.c src/ui.c \
		src/netscreen.c src/widgets.c src/status_copy.c src/look.c src/work.c src/config.c src/font_data.c -lm
	./build/test/screen_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/layout_test tests/layout_test.c src/layout.c
	./build/test/layout_test
	@# Over ps2sdk's own headers, as its WaitSemaEx's place is taken.
	cc -Wall -Wextra -Werror -Wno-cpp -D_EE -idirafter $(PS2SDK)/ee/include -idirafter $(PS2SDK)/common/include -o build/test/waitsema_test tests/waitsema_test.c src/waitsema.c
	./build/test/waitsema_test
	cc -Wall -Wextra -Werror -Itests/include -Isrc -o build/test/wire_test tests/wire_test.c src/wire.c src/work.c
	./build/test/wire_test
	@# A PC's connection over the console's own code: the commands its cases don't reach stay unresolved.
	cc -Wall -Wextra -Werror -Wno-cpp -Itests/include/session -Itests/include -Isrc -I$(HDD_DIR)/include -idirafter $(PS2SDK)/common/include -DLOADOUT_VERSION=\"$(VERSION)\" \
		-no-pie -Wl,--unresolved-symbols=ignore-all -o build/test/session_test tests/session_test.c src/control.c src/install.c \
		src/bench.c src/layout.c src/wire.c src/work.c
	./build/test/session_test
	cc -Wall -Wextra -Werror -I$(FAT_DIR)/include -o build/test/fatfs_test tests/fatfs_test.c $(FAT_DIR)/src/loadout_room.c
	./build/test/fatfs_test
	@# The USB stick's driver as Loadout Bay builds it (FAT_DIR's Makefile), over a stick in memory: ps2sdk's own warnings off.
	cc -w -r -nostdlib $(FAT_TEST) -o build/test/stick_driver.o $(addprefix $(FAT_DIR)/src/,fs_driver.c loadout_room.c fatfs/diskio.c fatfs/ff.c fatfs/ffsystem.c fatfs/ffunicode.c)
	cc -Wall -Wextra -Werror -Wno-cpp -Itests/include -I$(FAT_DIR)/include -idirafter $(PS2SDK)/iop/include -idirafter $(PS2SDK)/common/include \
		-o build/test/stick_test tests/stick_test.c build/test/stick_driver.o
	./build/test/stick_test
	@# The hard disk driver as Loadout Bay builds it (HDD_DIR's Makefile), over a disk in memory: ps2sdk's own warnings off, and
	@# ps2sdk's headers after the PC's.
	cc -w -r -nostdlib $(APA_TEST) -o build/test/apa_driver.o $(addprefix $(HDD_DIR)/src/,apa.c cache.c free.c journal.c password.c hdd.c hdd_fio.c loadout_list.c)
	cc -Wall -Wextra -Werror -Wno-cpp $(APA_TEST) -o build/test/apa_test tests/apa_test.c build/test/apa_driver.o
	@# The driver prints as it goes: only the test's own lines are shown.
	./build/test/apa_test > build/test/apa_test.txt; status=$$?; grep -a '^FAIL\|^apa: \|failure(s)' build/test/apa_test.txt; exit $$status

.PHONY: all clean test

include $(PS2SDK)/samples/Makefile.pref
include $(PS2SDK)/samples/Makefile.eeglobal
