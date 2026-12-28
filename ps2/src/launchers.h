// Launcher config parsing: which files a launcher starts (Confirm) and which drivers it loads (Never).
// Pure C, tested on the PC (`make -C ps2 test`). A later task reads the files on the console.

#ifndef LAUNCHERS_H
#define LAUNCHERS_H

#include "guard.h"

#include <stddef.h>

// FMCB covers FREEMCB.CNF, FREEHDB.CNF and OSDMenu's OSDMENU.CNF and OSDMBR.CNF (the same keys); FUNTUNA.CNF is
// FreeMcBoot 1.8's format with FunTuna's file names. All three kinds are read by the same rules.
enum launcher_kind
{
    LAUNCHER_FMCB,
    LAUNCHER_PS2BBL,
    LAUNCHER_FUNTUNA
};

// Adds the launch targets of a config to setup->confirm and its drivers to setup->never (mc? names both
// cards), arguments too (a loader may start the file one names); OSDMenu MBR's boot_<button>_arg or
// boot_<button>_arg<n> on pfs0: is read as a file in __system when every boot_<button> is $PSBBN, and is unparsed
// otherwise. Returns 0, or -EINVAL after setting setup->config_unparsed (a file the parser can't read might name a
// boot file, so the guard then treats every ELF and IRX as Confirm).
// named, when not NULL, has GUARD_LIST_MAX entries: named[i] is set to 1 for each setup->confirm[i] this config
// names, also one an earlier config added, so CONSOLE_INFO can tell which config names each target.
int launchers_parse(enum launcher_kind kind, const char *text, size_t length, struct guard_setup *setup,
                    unsigned char *named);

#endif
