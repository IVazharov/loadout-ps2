# See what's on the PS2

This page covers the Installed Games page: the games on the PS2 or on a USB stick or SD card, what you can change about them, and how a drive is set up. Back to the [README](../README.md).

## The games on the PS2

The page shows covers, sizes, memory cards and free space, read from the PS2 quickly: an 8 MB memory card of OPL's comes over in seconds.

You can change a game's title or modes, give games a memory card, or remove them.

- A new title shows in OPL the next time it lists the games.
- OPL's modes go into its settings file.
- F2 goes to the title of the game you selected, and Ctrl+S saves your changes, of several games too.
- **Connect again** keeps the games you selected, and what you typed and haven't saved.
- **Show its saves**, in a game's right-click menu, opens PS2 Setup's Memory cards tab on the card the game saves to, with its newest save selected. If the PS2 has none, it says so.
- A removed game is deleted for good. Loadout then asks whether its artwork and OPL settings go too. Its memory card stays.

### Change several games at once

Select several games with Ctrl or Shift and a click, or all of them with Ctrl+A. **GAME DETAILS** then changes OPL's modes and transfer for all of them, once Loadout has connected. With a drive picked it changes their modes, except on a drive for NHDDL alone, which has none.

- A filled box is a mode that only some of the games have on. Rest the mouse on it to see how many. A click turns it on for all of them, the next one off for all. **Undo changes** brings the filled box back.
- **Transfer** says "Mixed" where the games differ.
- **Save changes** asks once and lists the games. It changes only what you set, in each game's own settings file.
- If a game can't be changed, Loadout names it, says why, and changes the others.
- If the PS2 stops answering, or the drive is unplugged, Loadout says how many games were changed. Your changes stay: press **Connect again**, or plug the drive in again, then press **Save changes** once more.
- An unfinished install is left out by itself, so Ctrl+A always works. So is a game whose settings OPL keeps under another name, as some other tools install them. Both are named beside the count.

### Connect when Loadout starts

Loadout connects when you press **Connect**, or by itself after its own update. To have it connect at each start, tick **Connect when Loadout starts** in Settings, under the PS2's address.

- It connects only to that address, and never looks for the PS2 on your network.
- If the PS2 is off, Loadout says that it didn't answer and shows the games it listed last. **Connect** tries again.
- Once connected, it does what every Connect does, such as backing up the saves if you turned that on. But it asks nothing: a question waits until you press **Connect**, or open PS2 Setup or Apps.
- **Cancel** stops it while it waits for the PS2.
- With a USB stick or SD card picked, it doesn't connect.

### More than one PS2

Connect to the second PS2 as you did to the first: enter its address in Settings, or press **Find the PS2** there. Loadout asks what to call it, and calls the first one PS2 1. From then on:

- Choose a PS2 under **GAMES ON**, at the foot of the side rail or in Settings. Loadout connects to it, and every page shows that one. Until it is there, installs and all other changes wait. While Loadout works on a PS2, no other can be chosen, and the address in Settings can't be changed.
- **Rename…** and **Forget…** stand beside each PS2 in Settings. A forgotten one is no longer listed, and that is all: the backups of its saves, settings and files stay on this PC, and connecting to it brings it back.
- Earlier versions of OPL's settings and of a start-up menu come back only on the PS2 they are from. On the Memory cards tab, **Backups on this PC** says which PS2 each card is of, as its saves can go to either.
- Loadout knows a PS2 by itself and not by its address. If another one has the address, **Connect** looks for yours on the network, and asks before it goes to the other.

### Find a game

From ten games on there is **Find a game** over the list, here and on Install and Artwork. In a shorter list Ctrl+F brings it.

- It shows only the games whose title or disc ID holds each word you type. `pokemon` finds "Pokémon", and `SLUS-21005`, `SLUS_210.05` and `slus21005` are the same disc. On Install and with a drive picked, it looks in the file's name too.
- Esc clears it. Down or Enter goes to the first game shown.
- A game it hides is never selected, so **Remove…** and **Give memory cards…** only take games you can see. **Download artwork** and **Send to PS2** then mean every game shown, and say how many. **Install** alone takes the whole queue, and its button says so: "Install all 12 on PS2".
- Games whose changes you haven't saved stay shown, whatever you type.
- What you typed stays over **Connect again**. It goes when you pick another PS2 or drive, and where it would hide a game just added or given a new title.

### Choose the list's columns

A game's modes, transfer and partition are under **GAME DETAILS** when you select it. To see them for every game, right-click a column's heading and pick **Modes**, **Transfer** or **Partition**, or use **Columns** at the end of a game's right-click menu (Shift+F10). With a drive picked, **File** is there instead. **Reset columns** hides them again.

- The modes and the transfer in the list are those OPL goes by, from its settings file, as the last Connect read them. A dash means no modes. Modes that another tool left in the game itself don't show there, as OPL doesn't read them.
- Ctrl+C copies the selected games as text, with the columns shown. For the partition of every game, show the column, then press Ctrl+A and Ctrl+C.

### Your own pictures

On the **Artwork** page, select a game and press **Change picture…**, or drop a picture on the game. It can be the game's cover, its disc, the background of its info page (Square) in OPL, or one of its two screenshots. Any PNG or JPG will do. You see how the PS2 will show it, and **Use it** sends it.

OPL shows a game's artwork only with **Cover Art** turned on, in its Display Settings.

- **Download artwork** leaves your picture alone.
- **Take my picture away**, in the same window, brings back the downloaded one, or the one that only the PS2 or the drive had: that is copied to this PC before yours replaces it, and each PS2 and each drive gets its own back.
- Your picture stays on this PC. It comes with the game's next install, with **Send each game's artwork** ticked, and another PS2 or drive gets it the next time you send artwork there.
- The tick beside the buttons, Replace those on the PS2, also replaces the other artwork that the PS2 has already. It asks first where any would be lost.

## Loadout Bay on a USB stick

The first time, Loadout Bay starts on the PS2 from a USB stick. Until a PS2 has connected once, the page has a link that puts it there: **Put Loadout Bay on a USB stick…**. It then says what to do on the PS2. For another PS2, or a new hard disk, **Put on a USB stick…** in Settings does the same.

- Nothing on the stick is erased. A `loadout-bay.elf` that is there already stays as `loadout-bay.elf.bak`.
- The stick has to be FAT32, or FAT as some old ones are. The wLaunchELF that comes with FreeMcBoot and Free HDBoot shows an exFAT stick as empty, so Loadout copies to one only when you say that yours is newer.
- A USB hard disk is offered only when it is FAT32.

## A USB stick or SD card in this PC

Or pick a USB stick or SD card plugged into your PC, and see the games in its DVD and CD folders. They can be changed, given memory cards and removed in the same way. The Artwork page then copies their artwork to it. The picker says how much room is free.

- A new title there renames the game's files too, as its loader lists it by them. A file's name can't hold some signs, such as a colon or a question mark, so Loadout says what the title becomes while you type it, here and with **Change title…** on Install.
- The artwork and settings of a game removed there go with it, unless another copy of it stays on the drive.

Only USB and SD drives are offered, never the PC's own disks.

### Install to a drive

With a drive picked, **Install** and **Back up discs** write the games to it, each in the drive's `DVD` or `CD` folder. A CHD, or a CD's BIN, is written as an ISO.

- The files are named as the loader lists them: `SLUS_208.18.Title.iso` for OPL, or for OPL and NHDDL together. For NHDDL alone it is Redump's name for the disc, or else the game's title.
- A game gets its name only once it is whole and checked, so a loader never lists half a game.
- On a FAT32 drive, Install asks what to do with games over 4 GB: split them into 1 GB parts, which every OPL plays, compress them as ZSO for OPL 1.2, prepare the drive as exFAT, or leave them out. For NHDDL alone it offers only the last two.
- With OPL and NHDDL together, a game gets one memory card that both use, so its saves are there in either. A memory card device keeps a card for each game itself, so Loadout gives none there.
- When it's done, press **Eject** beside the picker. If a program is still using the drive, Loadout says which, where Windows knows it.

## Prepare a drive

**Prepare for PS2** beside the picker (or in **Settings**) erases a drive and gives it one partition, exFAT or FAT32 at any size, as OPL and NHDDL read it. Windows may ask for permission first.

It erases the whole disk and makes no copy first, so the question says how many games and memory cards go. When the disk has another drive letter, Loadout names it and prepares nothing: copy what you want to keep, delete the other volume in Windows' Disk Management, and prepare the drive again. Partitions without a letter are named in the question.

Loadout asks which file system the drive gets:

- exFAT, its first choice, holds games over 4 GB as they are. OPL 1.2 and NHDDL read it. Older programs can't, such as the wLaunchELF that comes with FreeMcBoot and Free HDBoot: start OPL or NHDDL from the memory card or the hard disk then.
- FAT32 is read by every OPL, but holds no file over 4 GB. Install asks whether to split a bigger game for OPL or compress it for OPL 1.2. NHDDL can't start either kind, so a drive for NHDDL needs exFAT for such games.

## Tell Loadout how the PS2 reads a drive

The first time you pick a drive, say:

- what the PS2 reads it through: a USB port, MX4SIO, a memory card device or its own hard disk, and
- which loader starts its games: OPL, NHDDL or both.

**Settings** keeps the answer for each drive, and **Change…** beside the picker changes it. Changing the loader renames the drive's games the way the new one lists them. A title you gave a game is replaced too, where OPL's list of game titles, or Redump's list for NHDDL, has the game. Split and compressed games keep their names when you change to NHDDL, as only OPL reads them.

For a drive that NHDDL reads, Loadout offers to get NHDDL and Neutrino onto it, and newer ones when they come out.
