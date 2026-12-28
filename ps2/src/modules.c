// The order of Loadout Bay's IOP modules (modules.h).

#include "modules.h"

#include <string.h>
#include <strings.h>

int modules_from_stick(const char *start_path)
{
    // "mass", in any case, then a unit's digits or none, then the colon: the USB stick's device in every form launchers give.
    if (start_path == NULL || strncasecmp(start_path, "mass", 4) != 0)
    {
        return 0;
    }

    const char *rest = start_path + 4;
    return rest[strspn(rest, "0123456789")] == ':';
}

void modules_order(const char *start_path, enum modules_group order[MODULES_GROUPS])
{
    int stick_first = modules_from_stick(start_path);
    int next = 0;
    order[next++] = MODULES_CARDS;
    if (stick_first)
    {
        order[next++] = MODULES_USB;
    }

    order[next++] = MODULES_NETWORK;
    order[next++] = MODULES_DISK;
    if (!stick_first)
    {
        order[next++] = MODULES_USB;
    }
}
