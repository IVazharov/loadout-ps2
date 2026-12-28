// Tests of modules.c built for the PC: `make -C ps2 test`.

#include "modules.h"

#include <stdio.h>
#include <string.h>

static int failures;

static const char *const names[MODULES_GROUPS] = {"cards", "USB", "network", "disk"};

static void expect_stick(const char *start_path, int expected)
{
    int got = modules_from_stick(start_path);
    if (got != expected)
    {
        printf("FAIL from the stick %s: %d, expected %d\n", start_path ? start_path : "(null)", got, expected);
        failures++;
    }
}

static void expect_order(const char *start_path, const enum modules_group expected[MODULES_GROUPS])
{
    // Filled with a value no group has, so a group the function leaves out shows.
    enum modules_group order[MODULES_GROUPS];
    memset(order, 0x7F, sizeof(order));
    modules_order(start_path, order);
    int seen[MODULES_GROUPS] = {0};
    for (int i = 0; i < MODULES_GROUPS; i++)
    {
        if ((unsigned)order[i] < MODULES_GROUPS)
        {
            seen[order[i]]++;
        }

        if (order[i] != expected[i])
        {
            printf("FAIL order for %s: place %d holds %s, expected %s\n", start_path ? start_path : "(null)", i,
                   (unsigned)order[i] < MODULES_GROUPS ? names[order[i]] : "nothing", names[expected[i]]);
            failures++;
        }
    }

    for (int group = 0; group < MODULES_GROUPS; group++)
    {
        if (seen[group] != 1)
        {
            printf("FAIL order for %s: %s loads %d times\n", start_path ? start_path : "(null)", names[group], seen[group]);
            failures++;
        }
    }
}

// Started from the stick, as launchers and wLaunchELF give it, in any unit and case.
static void test_from_stick(void)
{
    expect_stick("mass:/loadout-bay.elf", 1);
    expect_stick("mass0:/APPS/loadout-bay.elf", 1);
    expect_stick("mass1:/loadout-bay.elf", 1);
    expect_stick("MASS0:/BOOT/LOADOUT.ELF", 1);
    expect_stick("Mass:loadout-bay.elf", 1);
    // Every other place Loadout Bay starts from: the hard disk (OPL's and wLaunchELF's forms), a memory card, PCSX2's
    // host:, a disc, nothing; and names that only start like the stick's.
    expect_stick("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    expect_stick("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", 0);
    expect_stick("hdd0:__commonpfs0:/loadout-bay.elf", 0);
    expect_stick("mc0:/APPS/loadout-bay.elf", 0);
    expect_stick("mc1:/BOOT/BOOT.ELF", 0);
    expect_stick("host:loadout-bay.elf", 0);
    expect_stick("host:C:\\repos\\loadout\\ps2\\loadout-bay.elf", 0);
    expect_stick("cdrom0:\\LOADOUT.ELF;1", 0);
    expect_stick("massive:/loadout-bay.elf", 0);
    expect_stick("mass0/loadout-bay.elf", 0);
    expect_stick("mass", 0);
    expect_stick("", 0);
    expect_stick(NULL, 0);
}

// Unless started from the stick, the USB modules load last: a USB driver that fails, never returns from its start or
// takes the IOP's memory then comes after the network adapter's, the hard disk's and PFS's.
static void test_order(void)
{
    static const enum modules_group usb_last[MODULES_GROUPS] = {MODULES_CARDS, MODULES_NETWORK, MODULES_DISK, MODULES_USB};
    static const enum modules_group usb_first[MODULES_GROUPS] = {MODULES_CARDS, MODULES_USB, MODULES_NETWORK, MODULES_DISK};
    expect_order("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", usb_last);
    expect_order("hdd0:__commonpfs0:/loadout-bay.elf", usb_last);
    expect_order("mc0:/APPS/loadout-bay.elf", usb_last);
    expect_order("host:loadout-bay.elf", usb_last);
    expect_order("", usb_last);
    expect_order(NULL, usb_last);
    // From the stick it reads loadout-bay.cfg there, so the stick's modules come right after the cards'.
    expect_order("mass:/loadout-bay.elf", usb_first);
    expect_order("mass0:/APPS/loadout-bay.elf", usb_first);
    expect_order("MASS0:/BOOT/LOADOUT.ELF", usb_first);
}

int main(void)
{
    test_from_stick();
    test_order();
    if (failures)
    {
        printf("modules: %d failure(s)\n", failures);
        return 1;
    }

    printf("modules: all passed\n");
    return 0;
}
