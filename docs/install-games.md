# Install games

This page covers the **Install** page: what it takes, titles, artwork, memory cards and the check. Back to the [README](../README.md).

## Add games

Drag ISO, BIN and CUE, or CHD files, or folders with them, onto the **Install** page, or choose them there, then press **Install on PS2**. Loadout sends them over your network to the PS2's hard disk. A CHD is read as it's sent, with no converted copy on your disk.

For a game on a PS2 disc, press **From a disc…**, put the disc in the PC's drive and press **Back up this disc**: the game is installed as it is copied.

While games install, the side rail on every page and the taskbar button show how far it has got, and a Windows notification tells you when an install ends while Loadout isn't in front.

## Titles

Each game takes its title from OPL's list of game titles. A game the list doesn't have takes its file's name, made into a title ("King of Fighters XI, The (Europe)" gives "The King of Fighters XI"), or else its disc's label; when neither is a name, Loadout asks you for one.

**Change title…** in the list's right-click menu, or F2, puts a wrong title right first.

## Artwork, memory cards and the check

- **Send each game's artwork** gets the covers and sends them with the game. It is ticked at first.
- Each game can also get its own memory card, in OPL's VMC folder. A card a game already has keeps its saves unless you choose to replace it with an empty one. A card that holds saves is then backed up whole to this PC first, in `Documents\PS2 Saves\Whole cards`; where the new one doesn't fit, the old one stays.
- Loadout checks each game after installing it, by reading it back. **Skip the check** ends that early.

## To a USB stick or SD card

Pick a drive plugged into the PC at the top of the page, for a PS2 that loads games from USB, MX4SIO, a memory card device or an exFAT hard disk. Loadout writes them as OPL and NHDDL read them, each game in one piece with its artwork and, if you like, its own memory card, and reads each one back from the drive to check it.

A game over 4 GB on a FAT32 drive is split for OPL, compressed as ZSO for OPL 1.2, or the drive prepared as exFAT, as you choose. When it's done, **Eject** ejects the drive as Windows' own Eject does, and if a program is still using it, Loadout says which.

[Install to a drive](installed-games.md#install-to-a-drive) says how the files are named, and [Prepare a drive](installed-games.md#prepare-a-drive) how a drive is made ready.
