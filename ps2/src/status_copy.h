// What the status panel says of each status: the kind of news it is, the headline, and the line under it where the status
// brings no detail of its own.

#ifndef LOADOUT_STATUS_COPY_H
#define LOADOUT_STATUS_COPY_H

#include "status.h"
#include "widgets.h"

struct status_copy
{
    enum kind kind;
    const char *headline;
    const char *detail;
    // A second line in the bar's place, or NULL: how a change of OPL's partition ended. It stands while no PC is connected, and
    // LOOK_END_MS at least whoever connects, until a button leaves the first screen (ui.c).
    const char *more;
};

// For the first screen, in the line of STATUS_READY, when loadout-bay.cfg has a mistake: which one, Network says (config_load).
#define STATUS_MISTAKE_LINE "Mistake in loadout-bay.cfg. See Network."

extern const struct status_copy status_copy[STATUS_COUNT];

#endif
