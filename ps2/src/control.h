// The control protocol: Loadout reads the PS2's game library, installs games, and deletes and edits them over it.
// docs/bay-protocol.md describes the wire format.

#ifndef LOADOUT_CONTROL_H
#define LOADOUT_CONTROL_H

#include <ps2ip.h>

#include "look.h"
#include "status.h"

#include <tamtypes.h>

#define CONTROL_PORT 45060
#define CONTROL_PROTOCOL_VERSION 8

// Opens the control port. Returns 0, or -1 if it cannot be opened.
int control_open(void);

// Adds the control socket to a select set and returns it.
int control_add_fd(fd_set *set);

// Whether a request of this command is answered while a job that changes OPL's partition runs (opljob.h), or without one: 1
// or 0, which is -EBUSY.
int control_allowed(u32 command, int job);

// What a request does to files, folders and partitions, for the TV (ui_files_begin): by its command, and for some by the first
// field of its payload, length bytes. A game's install, an update of Loadout Bay and a job that changes OPL's partition have
// statuses of their own.
enum look_work control_work(u32 command, const u8 *payload, u32 length);

// Whether a PC last heard at last, in microseconds, has been silent too long by now, whatever Loadout Bay does meanwhile.
int control_idle(u64 now, u64 last);

// When select found the control socket readable, accepts Loadout and serves its
// requests until it disconnects or stays idle too long.
void control_serve_ready(fd_set *readable, status_report report);

#endif
