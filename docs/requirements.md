# What you need

This page lists what Loadout needs on the PC and on the PS2, and what has been tested. Back to the [README](../README.md).

Loadout does not set up the PS2 for you. Games reach the PS2 in one of two ways: over the network to its hard disk, or on a USB stick or SD card that Loadout writes on the PC. Each way needs its own things first.

## On the PC

- 64-bit Windows 11, version 24H2 or later, or 64-bit Windows 10.
- The x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), which Loadout does not include.
- To install over the network: a connection to the same network as the PS2.
- To install to a USB stick or SD card: a USB port for the stick, or a card reader for the card.
- To back up discs: a DVD drive, built in or USB. Backing up needs no PS2 at all.

Loadout keeps its lists in a SQLite database and uses the copy of SQLite that comes with Windows (`winsqlite3.dll`), so there is nothing to install. It uses no SQLite feature newer than version 3.12.2. To see your version, run `(Get-Item C:\Windows\System32\winsqlite3.dll).VersionInfo.ProductVersion` in PowerShell. If Windows has no such file, Loadout says so when it starts.

## On a PS2 with a hard disk

To install games over the network:

- A fat PS2 (SCPH-3000x to SCPH-5000x) with the official network adapter or a compatible one, and an internal hard disk. Slim models have no hard disk bay: they get their games from a USB stick or SD card instead.
- A hard disk formatted for the PS2. Loadout Bay does not format disks. wLaunchELF's HDD Manager can, which erases what is on the disk. Only the PS2's first internal hard disk is used, and it can hold up to 2 TB: Loadout Bay finds no hard disk in a PS2 with a larger one.
- A way to start homebrew and run an ELF from a USB stick, such as FreeMcBoot or Free HDBoot with [wLaunchELF](https://github.com/ps2homebrew/wLaunchELF), to start Loadout Bay the first time. Other launchers should work too, as long as they tell Loadout Bay where it was started from, which it needs to save its settings and updates. wLaunchELF and OPL's Apps menu are the ones it has been tried with.
- [Open PS2 Loader](https://github.com/ps2homebrew/Open-PS2-Loader), which plays the games. Loadout only installs them.
- A USB stick formatted as FAT32, to start Loadout Bay the first time. Loadout copies Loadout Bay to it. After that it lives on the hard disk. It also starts from a memory card, but updates sent from Loadout are saved only over its own file, `loadout-bay.elf`, on a USB stick or the hard disk.

### A disk that Sony's HDD Browser or the original PSBBN reads

Such a disk needs room in its first 128 GB. The disk driver of these two can't reach further, and they freeze once a partition lies past it, so Loadout Bay puts games only in the first 128 GB of such a disk.

- On a disk larger than that, the free space Installed Games and the TV show counts only that part and says so ("FIRST 128 GB FREE" on the TV).
- A game that doesn't fit there is skipped: "There isn't room for this game in the first 128 GB of this disk, the part Sony's HDD Browser can read."
- The 48-bit HDD Browser from Sony's Utility Disc Compilation 4, and HOSDMenu on a PSBBN Definitive disk, aren't limited. On a PSBBN Definitive disk, games go only in the PS2's part of it.
- Partitions already past the limit stay where they are, and Loadout says so once. To move a game out of there, remove it and install it again, as far as the first 128 GB have room.

## On a PS2 that plays from a USB stick or SD card

Any model, fat or slim, with no network adapter, hard disk or Loadout Bay:

- A way to read the drive: the PS2's USB port, for a USB stick or a card in a USB card reader; an MX4SIO adapter in a memory card slot, for an SD card; or a memory card device that loads games (MMCE). A fat PS2 can also play from a hard disk formatted exFAT in its bay, which Loadout writes while the disk is in a USB case on the PC.
- A loader that plays games from it: Open PS2 Loader 1.2, which is still a beta, or NHDDL with Neutrino. Loadout can put NHDDL and Neutrino on the drive for you; OPL you bring yourself.
- A way to start homebrew, such as FreeMcBoot, to start the loader. The wLaunchELF that comes with FreeMcBoot and Free HDBoot can't open exFAT, the file system Loadout chooses first when it prepares a drive: start the loader from the memory card or hard disk, use a newer wLaunchELF, or prepare the drive as FAT32.

### Turn on USB games in OPL

OPL lists the drive's games only when its **Settings → BDM Start Mode** is on. It is Off until you change it:

- Auto: OPL looks as soon as it starts. Manual: it looks when you open its BDM Games page.
- Set it once and save OPL's settings. For an MX4SIO adapter, also turn MX4SIO on under BDM Devices beside it.
- With Loadout Bay, you can set it on the **PS2 Setup** page instead, where it is **USB games**.

OPL keeps its settings, as a rule on the memory card, and uses them wherever it is started from, so starting it from the drive doesn't turn this on.

## What has been tested

Loadout is a prerelease, so back up anything you can't replace.

- The PS2: one real console with a hard disk, and the PCSX2 emulator. Several PS2s have been tested with that one and the emulator.
- Moving OPL to a partition of another size, removing the old one afterwards, and **Repair…** for a broken list of games: only in the emulator.
- Saves: on that console, saves were written to a real memory card, copied from it, deleted and put back, and a game loaded its save from one of OPL's memory cards that Loadout had changed. Not yet tried on a real PS2: formatting a memory card, a game loading a save that Loadout wrote to a real memory card, and starting FreeMcBoot from a card set up for several PS2 models after its saves were changed.
- Your own pictures as artwork: not yet looked at in OPL on a real PS2.
- USB sticks and SD cards: one USB stick on that console. OPL 1.2 beta started ISO, ZSO and split games from it as FAT32 and saved to their memory cards, and listed its games as exFAT. Games started by NHDDL from a stick have been tried only in the emulator, and MX4SIO adapters and memory card devices not at all.
- Backing up discs: one drive, a slim USB DVD writer, on Windows 11.
- Windows 10: on Enterprise LTSC 2021 (version 21H2), Loadout passes its tests, connects to Loadout Bay, and installs games, though its installs from there have only gone to Loadout Bay in the emulator. No other Windows 10 version has been tried. Apart from its LTSC editions, Microsoft does not support .NET 10 on Windows 10.
- Windows on Arm: not tested.

Please report problems on the [issues page](https://github.com/IVazharov/loadout-ps2/issues).
