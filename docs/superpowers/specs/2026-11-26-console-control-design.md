# Console control, part 1: path commands, the never-brick guard, and the Apps page

Date: 2026-11-26. Status: draft for the owner's approval. Goes into 0.12.0.

## Intent

The owner, on 2026-11-26: "If the bay can't control everything on the console, including installations, then make it capable of this." The trigger was small: putting a 2026 wLaunchELF build on the console "for good and not until the next restart", which Loadout Bay could not do because it writes only four fixed folders. The aim is bigger: Loadout on the PC does on the PS2 what today takes the controller and the TV (installing and updating apps, changing launcher and loader settings, memory cards, the USB stick in the PS2), for Loadout's users and for the developer's own console tests, which should need no TV steps.

The owner's hard rules: the console must never be bricked, whatever way it was hacked, and dangerous actions are preceded by a modal warning.

The work is four projects, in this order (owner's confirmation, 2026-11-26): (1) apps in OPL's partition, with an Apps page; (2) settings: OPL's and the launcher's menu; (3) memory cards; (4) the USB stick in the PS2 and a file browser for the other partitions. **This document covers project 1 and the foundation the other three reuse** (the Bay's path commands and its guard). Projects 2 to 4 get their own design later. A separate study looks at growing OPL's partition (`Documents\Loadout-Research\opl-partition-grow\`); it is not part of this design.

## Goals

- Loadout Bay gets file commands that take a device path (a hard-disk partition now; memory cards and the USB stick in later projects), instead of one of four fixed folders.
- Loadout Bay itself holds the never-brick guard: it refuses protected files whatever the PC sends, so an old, broken or modified PC client can't get past it.
- Writes the guard marks as dangerous need a "confirmed" mark, which Loadout adds only after the user said yes in a modal warning.
- An Apps page in Loadout: the apps in OPL's partition (`APPS/<name>/`, listed in OPL's Apps tab), install known apps downloaded from their GitHub releases, add any ELF from a file, update, remove.
- The 2026 wLaunchELF build installed on the owner's console for good, listed in OPL's Apps tab.
- Loadout Bay always reachable without depending on one OPL (the owner's menu answer, 2026-11-26: "Loadout Bay should stay both in OPL (all versions if you need many) and the Free HDBoot's menu."): listed in OPL's Apps tab (every OPL on the console reads the same `APPS` folder) and given its own entry in the launcher's menu (Free HDBoot's on the owner's console; FreeMcBoot's, PS2BBL's or OSDMenu's where those are found). Adding that entry writes the launcher's settings file, a Confirm write with a backup, done once with the user's yes. This brings one piece of project 2 forward.
- SpeedTest commands for the same, so console tests can be scripted.

## Non-goals (project 1)

- Editing the launcher's menu or OPL's settings (project 2), memory cards (project 3), the USB stick in the PS2 and a partition browser (project 4).
- Growing OPL's partition (separate study).
- Making, deleting, resizing or formatting partitions; raw sector writes; NVRAM writes. None of these are ever in scope.

## Anti-goals (a failure even if it works)

- Any write that can stop the console from starting, lose the exploit, or need the disk or card pulled.
- Any way for a file command to get past the guard, from any client, including an old Loadout or a hand-made one. Running a program from memory (`ELF_RUN`) stays open, as starting homebrew from wLaunchELF is; `ELF_SAVE` goes through the guard too and writes only a Loadout Bay file in a Free place, never a boot path (the owner's menu answer, 2026-11-26: "Guard commands + save"; signed Bay programs may come later).
- A user setting or app replaced silently, with no way back.

## Constraints

- OPL's partition is small: 128 MiB as OPL makes it; the owner's has 3.8 MiB free. Every install checks the room first (as `BayUpgrade.CheckRoomAsync` does for the Bay) and says how much is needed. A Bay update must still fit afterwards.
- The Bay already loads `rom0:MCMAN`/`MCSERV` and the USB drivers (`usbd`, `usbmass_bd`, `bdm`, `bdmfs_fatfs`), so the later projects need no new drivers. Project 1 should not grow the ELF noticeably.
- File commands get `-EBUSY` while an install is open (as today); they share OPL's partition mount (`files.c`).
- The protocol version stays 8 (builder check; my call): the new commands get new numbers, as 0.11.0 added its install and check commands. A Bay that doesn't know a command answers `-ENOSYS`, which tells the Apps page it needs the new Bay; Loadout 0.11.x keeps working with the new Bay, which matters because the owner's console runs the 0.12 Bay while release/0.11 patches are tested on it.
- Loadout's rules: version `0.12.0-dev.N` per executable change; the README follows every user-visible change in the same commit (ReadmeTests); public text tone (no alarming words); the owner does nothing by hand.

## Approaches considered

1. **Path commands + Bay guard (chosen by the owner).** One set of file commands for any place; the guard and the "confirmed" mark live in the Bay; the Apps page is built on top; projects 2 to 4 reuse the commands and only add devices and pages. Bigger first step.
2. **Task commands.** The Bay learns whole tasks (install app, remove app, later set an OPL setting, back up a card). Smallest surface, but every new area needs new Bay commands and a Bay update.
3. **Extend today's folders.** `APPS/<any name>` beside ART/CFG/VMC. Quickest for wLaunchELF, but projects 2 to 4 would need a new design anyway.

## The never-brick guard

The research (`Documents\Loadout-Research\console-hacks\report.md`, 2026-11-26) found that Free HDBoot is one of many ways: FreeMcBoot on a memory card (about half of hacked consoles), the OpenTuna family, modchips, PS2BBL, OSDMenu, PSBBN Definitive with HOSDMenu or OSDMenu's MBR, Sony's HDD-OSD, FreeDVDBoot. They share a few boot chains, so the guard is rules over places, not a list of products.

The Bay sorts every path into one of three classes:

- **Never** (refused always, no flag unlocks it): the hard disk's `__mbr` (and no raw sector writes at all); the boot files in `__system` and `__sysconf` (`osd/`, `osd100/`, `osdmenu/`, `p2lboot/`, `fsck/`, and the executables and IRX files under `FMCB/`, `PS2BBL/`, `softdev2/`, `BOOT/`); the partitions `__net`, `__contents`, `__linux.*`, `__.POPS*`; Loadout Bay's own folder (written only by `ELF_SAVE`); and every IRX or launch path a launcher config names as a driver. On memory cards (project 3): every `B?EXEC-SYSTEM`, `B?EXEC-DVDPLAYER`, `B?DATA-SYSTEM`, the icon-exploit folders (`OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA`, `BXEXEC-FUNTUNA`, whose 2099 dates must not change), FMCB's `SYS-CONF` drivers and `.dat` files, and the payload targets of an icon exploit (`BOOT/BOOT.ELF` and so on); a multi-install card is read-only. On the USB stick (project 4): never create `RESCUE.ELF`, `PS2BBL/CONFIG.INI`, `FREEMCB.CNF`, `FUNTUNA.CNF`.
- **Confirm** (needs the confirmed mark; the old file is kept as a backup): launcher and loader settings files (`FREEMCB.CNF`, `FREEHDB.CNF`, PS2BBL's INI files, OSDMenu's `.CNF` files, `FUNTUNA.CNF`, OPL's `conf_*.cfg`, `__common/OPL/conf_hdd.cfg`); any file a launcher config names as something it starts (on the owner's console: Free HDBoot starts `hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF`); deleting anything outside the app being removed.
- **Free**: everything else in the partitions project 1 may write.

In project 1, writes are allowed only inside OPL's partition; other partitions may be read (mounted read-only) so the Bay can find the console's setup. Projects 2 to 4 open further places class by class.

**Finding the setup at run time** (before the first path command of each connection, cached until it ends; a card or stick changed meanwhile is seen at the next connection, and Loadout's Apps page connects again on F5): read `rom0:ROMVER`; read the hard-disk-boot flag with `sceCdReadConfig` (read only); list the APA partitions; read APA sector 0's header fields read-only (`osdStart`/`osdSize`, the APA-Jail magic `APAJ`); mount `__system` and `__sysconf` read-only and look for the known launchers' files; list both memory cards and the USB stick in the PS2, read-only (most hacked consoles boot from a card; builder check, my call); parse every launcher config found on any of them (`FREEHDB.CNF`, `FREEMCB.CNF`, PS2BBL's `PS2BBL.INI`/`CONFIG.INI`, OSDMenu's `OSDMENU.CNF`/`OSDMBR.CNF`, `FUNTUNA.CNF`) and add each launch path to Confirm and each IRX path to Never. A config the Bay can't parse makes everything it might name Confirm, never Free. An APA-Jail disk is read-only to project 1 apart from OPL's partition, if it has one.

**Backups and the way back** (builder check, my calls): the Apps page offers "Restore the previous version" for a file with a `.bak`; restoring a Confirm file is itself a Confirm write. Removing an ordinary app (after a question) deletes its folder with its `.bak` files. Backups are never deleted to make room without the user's yes: when an install doesn't fit, the room question lists the backups whose removal would make it fit.

**Writing safely:** every write goes to `<name>.part`; the commit checks the size, flushes, renames the old file to `<name>.bak` (one generation, replacing an older `.bak`), then renames `.part` over the name, and syncs PFS. A failed or cut-short write deletes the `.part` (as `files.c` does today). Deletes of Confirm files rename to `.bak` instead. The session ends with every file closed and PFS synced, so a power-off between sessions leaves a clean file system (wLaunchELF issue #74 was a dirty PFS at power-off).

## Game installs on APA-Jail disks

The guard covers today's game installs too (the owner's menu answer, 2026-11-26: "Fence installs"). On a PSBBN Definitive disk (APA-Jail: the magic `APAJ` in sector 0 and a PC partition table whose first entry is the APA area), Loadout Bay's partition code does not know where the APA area ends, so a new game could be placed past it, over the RECOVERY and exFAT partitions. `INSTALL_BEGIN` reads sector 0 read-only, and refuses a game whose partitions would end past the APA area, with a status Loadout tells as "There isn't room in the PS2's part of this disk". As part of this work, check PSBBN's installer for whether it leaves free APA space (whether the risk is real for 0.11.2 users); if it is, propose a 0.11.3 fix on release/0.11 to the owner.

## The Bay's new commands (still protocol 8)

Paths are text: `hdd0:<partition>/<path>` (for example `hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF`); later `mc0:/…`, `mc1:/…`, `mass0:/…`. Segments are 1 to 64 characters of letters, digits, space, `_`, `.`, `-`, `+`, `(`, `)`; never `.` or `..`; the whole path at most 255 bytes. Devices other than `hdd0:` answer `-ENOTSUP` in project 1.

- `CONSOLE_INFO`: the setup found (ROMVER, hard-disk boot on/off, launchers found with their config paths, OPL's partition name and free space, APA-Jail or not).
- `PATH_LIST <dir> <first>`: entries with name, file or folder, size, and date, paged like `FILE_LIST`.
- `PATH_CLASS <path>`: Never, Confirm or Free, with a short reason the app shows in its warning ("Free HDBoot starts this file from its menu").
- `PATH_READ`, `PATH_WRITE`, `PATH_COMMIT`: as `FILE_READ`/`FILE_WRITE`/`FILE_COMMIT`, with a flags word whose bit 0 is "confirmed".
- `PATH_MKDIR`, `PATH_DELETE` (a file, or a folder with everything in it, which the app uses for removing an app), `PATH_RENAME` (same folder only): with the same flags word.

Statuses: `-EACCES` with a reason for Never, a new status (for example `-ECANCELED`) for Confirm without the mark, the existing ones otherwise. The old `FILE_*` commands stay as they are, so today's Loadout keeps working with the new Bay, and an older Bay answers the new commands with `-ENOSYS`.

## The Apps page (Loadout)

A new page in the rail. Like Installed Games, it needs the Bay (Connect).

- **Apps on the PS2:** each folder in OPL's `APPS` with a `title.cfg`: title, version (told by the ELF's hash against the known apps' releases; "unknown version" otherwise), size, and Update… or Remove…. Loadout Bay is listed but can't be removed. Removing or replacing an app a launcher starts (the OPL Free HDBoot starts) shows a modal naming the launcher entry that would stop working; the old file is kept as a backup. Updating the OPL a launcher starts replaces it in place only while Loadout Bay has its own launcher entry (so the Bay can still be reached to restore the old OPL if the new one doesn't start); without one, the new OPL is installed beside it in its own folder, and the page offers the Bay's launcher entry first (my reading of the owner's answer). A free-space line for OPL's partition.
- **Get more:** the known apps, downloaded from their GitHub releases and checked against the sha256 digests GitHub publishes: wLaunchELF (ps2homebrew/wLaunchELF, the rolling `latest` build), NHDDL with Neutrino (the existing `NhddlPackage` code), OPL 1.2 beta and OPL 1.1 (ps2homebrew/Open-PS2-Loader). Each goes into `APPS/<name>/` with a `title.cfg` (`title=` and `boot=`) so OPL's Apps tab lists it. A room check comes first.
- **Add an app from a file…:** any ELF, with a title the user types; Loadout checks that it is a PS2 ELF before sending.
- **Updates:** with Settings' update check on, "Update to <version>" for a known app whose newer release is out, also for copies another tool installed (found by hash).
- Every write the Bay classes as Confirm goes through a modal that says what may stop working and that the old file is kept; the confirmed mark is set only by that modal's yes.

## SpeedTest

`<ip> console`, `<ip> path list|get|put|rm|mkdir|class <path>` (with `--confirmed`), and `<ip> app install <elf> --name <folder> --title <title>`, mainly so console tests need no TV steps.

## Testing

- Host C tests (`make -C ps2 test`) for path parsing and the guard's classes: every Never rule, launcher configs that name paths, a config that can't be parsed, APA-Jail.
- .NET tests for the wire, the known-app catalogue (release parsing, digests), the installer (title.cfg, room check) and the page's rules.
- PCSX2: install wLaunchELF as an app on its disk and see OPL's Apps tab list and start it; refusals for `__mbr`, `__system/osd/` and Loadout Bay's folder; the Confirm modal and its `.bak`; a power-off simulated by closing PCSX2 between sessions, then the PFS still clean (wLaunchELF's HDD checker or pfsshell).
- The owner's console, one round: the new Bay sent and saved, wLaunchELF installed by the Apps page, then after a restart OPL's Apps tab lists wLaunchELF and starts it.

## Left to the builder

Command numbers and payload layouts; status code choices; paging size; how long the setup cache lives; the Apps page's layout and wording (Loadout's tone rules apply); the APPS folder names for the known apps; how the known-app catalogue is stored and refreshed; how the version of an app installed by another tool is shown when its hash is unknown.
