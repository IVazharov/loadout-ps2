# Apps on the PS2

This page covers the **Apps** page: what it lists, how to add apps, how versions and updates work, and what Loadout leaves alone. Back to the [README](../README.md).

## What the page lists

The **Apps** page lists the apps in OPL's Apps tab and puts more there. wLaunchELF, NHDDL with Neutrino, OPL 1.1 and OPL 1.2 beta come from their releases on GitHub, checked before they reach the PS2.

The page also lists a program in OPL's apps folder that only a launcher's menu starts, such as the OPL Free HDBoot starts. Loadout updates or restores it in place, without ever adding it to OPL's Apps tab.

## Add an app

**Add an app** puts any other app on the PS2, under the name you give it. It has three ways in:

- **From GitHub…** takes the link of a project on GitHub and installs a release you choose from it. The app gets its short name when the release files share one, such as PS2BBL, else the project's name.
- **From a file…** takes a PS2 program (.elf) from this PC, or a zip or 7z archive holding one.
- **From a folder…** takes a folder holding a PS2 program and the files it needs, such as an archive you unpacked.

A program in an archive or a folder goes with every file in its folder and below it. A readme or other text file whose name Loadout Bay can't write is left out, as the result says.

When a release, an archive or a folder holds several PS2 programs, you choose the one OPL's Apps tab starts. The list starts on the one for the hard disk.

Loadout opens zip and 7z archives of up to 64 MB, from GitHub up to 32 MB. Unpack a bigger one, or another kind such as a .rar, on this PC and add its folder. An app's folder can hold up to 1,000 files and 256 MB.

## Follow an app, its versions and updates

An app added from GitHub is then followed like the apps Loadout knows, with its versions, **What's new** and updates.

- Loadout remembers the projects it follows, so MORE APPS offers them on any PS2 they aren't on. **Stop following…** there forgets one.
- A copy already on a PS2 stays as it is, and its **Update…** or **Versions…** works as before.
- **Update…** puts a newer version in place and keeps the one it replaces, so **Restore previous version…** brings it back.

The **Latest** column shows the newest version next to the one on the PS2 (for OPL by its build number, as the Version column). Its **What's new** link goes to the release notes, or for a daily build, to the changes since the one on the PS2.

## How each app follows its releases

Each app follows its releases in its own way: NHDDL each stable release, wLaunchELF and OPL 1.2 beta every new build, and OPL 1.1 stays on 1.1.0.

**Versions…**, and **Choose a version…** under MORE APPS, choose another way:

- the newest stable release,
- every new build with test builds (of a project with several daily builds, the one tagged latest), or
- one release kept as it is.

They also put another version next to the one on the PS2 as a separate app, or in its place. A copy Loadout named after its version, such as NHDDL 1.2.0, then takes the new version's name in OPL's Apps tab too.

A small `loadout.cfg` in each app's folder says how it follows and which release it is. So another PC knows it too, and follows a GitHub project it names from then on.

## When an app doesn't fit

Apps go into OPL's partition, which is often only 128 MB. If an app has no room there, Loadout says how much it needs and how much is free, and changes nothing. **Make OPL's partition bigger…** beside that moves OPL to a bigger partition: [PS2 Setup](ps2-setup.md#change-the-size-of-opls-partition) has the details. Then add the app again. Or remove an app you don't use.

If deleting the previous versions Loadout kept of your apps would make enough room, it offers that first.

Once the partition is almost full, the page says so after each Connect, with the same link. Loadout Bay's next update goes there too.

## Remove an app

**Remove…**, in the list's right-click menu, takes an app off the PS2, with the previous version Loadout kept of it. Everything in its folder is copied to this PC first and checked, as an emulator may keep your saves beside its program. The question names the files that may hold saves and says where the copies go, in the folder for **Files from the PS2** in Settings. **Show on this PC**, beside the result, opens them. From 1 GB on, you can choose to remove an app without a copy, unless it may hold saves.

If something in the folder can't be copied, such as a damaged save, the app stays on the PS2 and Loadout says why. **Show in Files** then opens its folder on PS2 Setup's **Files** tab, which connects by itself.

Loadout Bay stays, and so does an app a launcher starts.

## Start Loadout Bay from your launcher's menu

Loadout Bay can add itself to the menu of the launcher your PS2 starts with, such as Free HDBoot, FreeMcBoot or OSDMenu, or to a key of PS2BBL's. Then if an updated OPL ever doesn't start, you can still start Loadout Bay and put the old OPL back.

Two launchers are left alone:

- FunTuna's menu can't start anything from the hard disk, so it doesn't take Loadout Bay.
- HOSDMenu's menu on a PSBBN Definitive disk is left as it is, as PSBBN's installer writes it again each time you sync from the PC.

## When a new Loadout Bay doesn't answer

Loadout sends a new Loadout Bay over the network. If no PC reaches it within 3 minutes, the PS2 goes back to the saved one by itself: connect again then.

It can't do that when the PS2 crashes, or when the new one stops while it starts the drive that the saved one is on. For one saved on the hard disk, that goes for the network adapter too. Switch the PS2 off and on then: it starts the saved Loadout Bay as before.

## You say yes first

A launcher's settings and the program a launcher starts change only after you say yes. Each keeps its old file, and a launcher's settings are also kept as a dated copy on this PC, in `Settings` in the folder for **Files from the PS2**: `Documents\PS2 Files`, unless you change it in Settings. The Apps page says what changes first.

## What Loadout never changes

Loadout never changes the files and drivers the PS2 needs to start, its boot sectors, FreeMcBoot's own folders on a memory card where it is set up for several PS2 models, or the `BOOT/BOOT.ELF` that modchips start from a memory card with a system update on it.

## Which settings Loadout Bay reads

Loadout Bay reads the settings of FreeMcBoot, Free HDBoot, FunTuna, PS2BBL (1.2.0's too), OSDMenu and PSBBN Definitive, menus naming a few hundred files included, wherever those launchers keep them. It reads and writes memory cards and the PS2's USB stick too, where launchers keep their settings.

## If two pages need the PS2 at once

The second page waits its turn and says so.
