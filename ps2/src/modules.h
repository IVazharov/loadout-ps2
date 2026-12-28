// The order Loadout Bay loads its groups of IOP modules in (main.c's load_modules), so that a USB driver that fails,
// never returns from its start or takes the IOP's memory can't keep the network adapter, the hard disk or PFS from
// loading. Pure functions, with host tests (tests/modules_test.c).

#ifndef LOADOUT_MODULES_H
#define LOADOUT_MODULES_H

enum modules_group
{
    // The BIOS's SIO2MAN, MCMAN and MCSERV: memory cards, and the controllers on SIO2MAN. Without them Loadout Bay stops.
    MODULES_CARDS,
    // bdm, the FAT driver, usbd and usbmass_bd: the USB stick. Without them it goes on, and mass0: is -ENODEV.
    MODULES_USB,
    // DEV9, netman and the network adapter's driver. Without them it stops.
    MODULES_NETWORK,
    // The hard disk's ATA and APA drivers, then PFS. Without them it runs with no hard disk.
    MODULES_DISK,
    MODULES_GROUPS,
};

// Whether start_path, Loadout Bay's argv[0], is on a USB stick (mass:, mass0:, any unit, any case), where it reads
// loadout-bay.cfg beside itself, so the USB modules must load before that.
int modules_from_stick(const char *start_path);

// The groups in the order they load: the cards' first; then the stick's, only when Loadout Bay started from the stick;
// the network's, the hard disk's (with PFS); and the stick's last otherwise.
void modules_order(const char *start_path, enum modules_group order[MODULES_GROUPS]);

#endif
