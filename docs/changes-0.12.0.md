# Every change in Loadout 0.12.0

This page lists what is new, changed and fixed in Loadout 0.12.0 since 0.11.2, in detail. The [changelog](../CHANGELOG.md) has the short list. Back to the [README](../README.md).

## Added

### Games on a USB stick, an SD card or an external drive

- **Installed Games**, **Install** and **Artwork** have a picker at the top: the PS2 over the network, or a drive plugged into this PC. Only USB drives and SD cards are offered, never the PC's own disks.
- **Install to X:** (your drive's letter) writes ISO, BIN and CUE, and CHD files to the drive. Each game is read back to check it, unless you turn that off, and a loader never lists one that is only half there. **Back up discs** can install to the drive too, also while it copies a disc.
- FAT32 holds no file over 4 GB. For a bigger game, Install asks whether to split it for OPL, compress it for OPL 1.2, prepare the drive as exFAT or leave the game out.
- **Prepare for PS2…** erases a whole drive, with every partition on it, and formats it as exFAT, or as FAT32 at any size. It makes no copy, so it first says how many games and memory cards are on it, and asks. It leaves alone a disk that has another drive letter.
- The first time you pick a drive, you say what the PS2 reads it through, such as its USB port or an MX4SIO adapter, and whether OPL, NHDDL or both start its games. Loadout names the games to suit, and renames them if you change the loader.
- For NHDDL, Loadout can put NHDDL and Neutrino on the drive, and newer ones when they come out.
- On a drive you can change titles and modes, give memory cards and remove games as on the PS2. A removed game is deleted for good; its memory card stays.
- **Eject** ejects the drive as Windows does. If a program is still using it, Loadout says which.

Games started by NHDDL from a stick have been tried only in the PCSX2 emulator, and MX4SIO adapters and memory card devices not at all. More in [See what's on the PS2](installed-games.md).

### Saves and memory cards

- PS2 Setup's **Memory cards** tab lists the saves on the PS2's two memory cards, on OPL's game cards on the hard disk or a drive, and on PCSX2's cards, with their names, covers, icons and dates.
- **Back up** copies saves to `Documents\PS2 Saves`, and **Restore…** brings an earlier version back. Loadout asks once whether to back up new and changed saves at each Connect. It then keeps the newest 5 versions of each save, and its first.
- **Copy to…** copies or moves saves to another card, also between the PS2 and PCSX2.
- **Add from a file…** takes saves as save sites share them (.psu, .max, .cbs, .sps, .xps and .psv), and **Export…** saves yours as .psu files.
- Before Loadout deletes or replaces a save, or formats a card, it backs up what is there, and **Put it back** undoes a delete. It asks first about a save that can't be read. The files that start the PS2, such as FreeMcBoot's, are locked.
- **Back up the whole card** keeps a card as one .ps2 file, which PCSX2 can use too.
- **Delete this card…** makes room in OPL's partition: it deletes one of OPL's game cards, such as that of a game you removed, once it is backed up.
- If the PS2 goes off or a card is pulled out during a change, the next Connect checks the card and puts it right, or asks you.
- **Show its saves**, in the right-click menu of a game on Installed Games, opens the card the game saves to.

More in [Saves and memory cards](memory-cards.md).

### PS2 Setup

- The **PS2 Setup** page (Ctrl+6) shows the launcher the PS2 starts with, the OPLs on it, and where OPL reads its settings from.
- **OPL's settings** changes OPL's start modes, its Default Menu, the devices it looks for games on, and its network settings, in plain words with OPL's own names beside them.
- **Start-up menu** renames, reorders, removes and adds items in the menu of FreeMcBoot, Free HDBoot, FunTuna and OSDMenu. For PS2BBL it sets what each button starts.
- Before it changes a setting or a menu, Loadout lists what changes and asks. The old file is kept on the PS2 and on this PC, and **Restore previous settings…** and **Restore previous menu…** bring it back. Loadout never takes away the last way to start Loadout Bay.
- **Files** shows the USB stick in the PS2, both memory cards and the hard disk's partitions as files and folders. Copy both ways, also by dragging files in from File Explorer, make folders, rename and delete.
- What you delete on **Files** is copied to this PC first, so **Put it back** undoes it. **Delete…** never takes a memory card or a save without a copy.
- **Files** also makes and removes partitions. A removed partition doesn't come back, but its files are copied to this PC first too.
- Only this goes without a copy, for good, and Loadout asks first: big files or a whole partition, if you choose so, and damaged files that can't be read, in a partition also a damaged memory card.
- **Repair…** on **Files** mends the hard disk's list of games where a power cut broke it.
- **Change size…** on **Files** moves OPL's apps, artwork, settings and memory cards from its partition, often of only 128 MB, to a new one of 512 MB to 8 GB. Where a memory card, artwork or an app finds no room, **Make OPL's partition bigger…** is beside the message. The old partition stays as a backup until you remove it. So far, this has been tested only in the PCSX2 emulator.
- If the PS2 loses the note of which partition OPL uses, Loadout says so, and **Choose the partition…** sets it again.

More in [Set up the PS2](ps2-setup.md).

### Apps

- The **Apps** page (Ctrl+5) lists the apps in OPL's Apps tab and installs wLaunchELF, OPL 1.1, OPL 1.2 beta, and NHDDL with Neutrino from their releases on GitHub.
- **Add an app** puts any other homebrew there: from a project's link on GitHub, from a file (.elf, zip or 7z) or from a folder.
- The **Latest** column says when a newer version is out, and **What's new** shows what changed. **Update…** keeps the version it replaces, and **Restore previous version…** brings it back.
- **Versions…** picks another release, or keeps an app on the one it has.
- **Remove…** copies everything in the app's folder to this PC first, as an app may keep saves there.
- Loadout Bay can add itself to the menu of Free HDBoot, FreeMcBoot or OSDMenu, or to a button of PS2BBL's, so it still starts if an updated OPL ever doesn't.

More in [Apps on the PS2](apps.md).

### Install, Installed Games and Artwork

- **Put Loadout Bay on a USB stick…** gets a stick ready for a PS2's first start. It is on Installed Games until a PS2 has connected once, and then in Settings, as **Put on a USB stick…**. Nothing on the stick is erased.
- Drag games or folders from File Explorer onto **Install**. **Change title…** in its list, or F2, puts a title right before the game is installed.
- While games install, the side rail on every page and the taskbar button show how far it is, and a Windows notification says how it ended when Loadout isn't in front.
- Select several games on Installed Games, and **GAME DETAILS** changes OPL's modes and transfer for all of them at once.
- **Find a game**, from ten games on or with Ctrl+F, shows only the games whose title or disc ID holds what you type.
- **Change picture…** on Artwork, or a picture dropped on a game, gives it a cover, disc, background or screenshot of your own. **Download artwork** never replaces it.
- Connect to a second PS2, give it a name, and choose between them under **GAMES ON**, at the foot of the side rail. Loadout knows each one even when its address changes.
- **Connect when Loadout starts**, in Settings, is off until you tick it.
- **Save as a file…** on Logs saves what Loadout did, to send with a question. Game titles, file names and the PS2's address on your network are in it; your Windows user name isn't.

### Loadout Bay

- If a new Loadout Bay that Loadout sent can't be reached, the PS2 goes back to the saved one by itself after about 3 minutes. If it doesn't, switch the PS2 off and on.

## Changed

- **Apps** and **PS2 Setup** are new in the menu, so Settings, Logs and About are now Ctrl+7 to Ctrl+9. **Backup** is called **Back up discs**.
- **Connect** needs no address any more: it finds the PS2 on your network. The button that looks for it is called **Find the PS2** now, and connects too.
- Installed Games hides PARTITION, MODES and TRANSFER at first. They are in **GAME DETAILS** for the game selected, and a right-click on a column's heading shows them for every game.
- **Revert** on Installed Games is now **Undo changes**.
- **Put on the hard disk…**, for Loadout Bay, is on the Apps page. Installed Games offers it only until Loadout Bay is there or in your start-up menu.
- Loadout Bay saves its updates only over a file named `loadout-bay.elf`. If you gave yours another name, name it so again.
- **Replace artwork already on the PS2** is now **Replace those on the PS2**, and asks first, with how many pictures would go. Until now it replaced pictures you had put there by hand without a question.
- On Install, **Add folder…** looks in the folders inside too, so there is one button in place of two, and **Back up a disc…** is now **From a disc…**. The list has fewer columns; a right-click on a heading shows the others.
- When an install replaces a game's memory card with an empty one, a card with saves is backed up whole to this PC first. If the new card doesn't fit, the old one stays.
- On Back up discs, **More ▾** has Show report, Save report… and both conversions. How copies are kept and what an install adds are each one line with **Change ▾**.
- **Backup folder** in Settings is now **Disc copies**, beside the folders for saves and for files from the PS2.
- Pages take turns with the PS2: one that has to wait says which page is using Loadout Bay, and **Cancel** ends the wait.
- Closing Loadout asks first while anything is being copied, changed or prepared, and says what closing would stop.
- Sizes and dates look the same whatever region Windows is set to, such as "4.8 MB" and "24 Dec 2026, 22:52".
- The TV says "Loadout is copying or changing files" and "Leave the PS2 on." while Loadout works on the PS2, and "Ready for the next one." only when nothing is left to do. Its network line says Automatic or Fixed, where it said DHCP or STATIC.

## Fixed

### Install, Installed Games and Artwork

- Files added on Install while Loadout still looked at the ones added before threw the first ones out of the list. They wait their turn now.
- The list on Installed Games showed the modes and transfer stored in the game itself, not those in OPL's settings, so a mode saved in GAME DETAILS never showed there. It shows OPL's now.
- Without the internet, **Download artwork** said that games have no artwork online. It now says that it couldn't look, and goes on the next time.
- When the PS2 went off just as a game's OPL settings were saved, the game could lose them, such as the link to its memory card. Loadout puts them back now. Settings that can be read only partway are left as they are.
- When Loadout Bay stopped answering, an install stood still without a word. It ends after half a minute now. And one file that Windows won't let Loadout read no longer stops the games after it.
- With two PS2s, an install, a removal or new settings went to whichever had the address. Now they go only to the PS2 whose games are shown.
- When the hard disk could read a list only partway, Loadout showed fewer games than there are. It says so now.
- For games whose settings OPL looks for under another file name, as some tools install them, memory cards and modes that Loadout gave never worked. Both are off for these games now, and say why.
- Deleting a removed game's artwork and settings no longer takes them from another copy of the same disc.
- **Connect again** keeps the games you selected.
- Artwork showed the game list from the last Connect without saying so. It now says **SAVED LIST** and from when, as Installed Games does.
- The last word or two of what Loadout says about a job, often what to do next, could be cut off. The line now always goes on below.

### Back up discs

- A copy that doesn't match Redump, or wasn't checked yet, could look like a good one: when it had been compressed to a CHD, a green "Compressed …" took the place of the warning. The warning stays now. If you backed up discs with 0.11.0, 0.11.1 or 0.11.2, look at the **Result** column of your copies: it was right all the time. Where it says **Doesn't match**, **Back up again** reads the disc once more.
- A copy made without the internet stayed **Not checked yet** for good. Loadout now checks such copies by itself once it has Redump's list, those you already have too.
- When redump.org took the connection but sent nothing, a disc that OPL's list of game titles doesn't have showed "Insert a PS2 disc" for 10 minutes. The page now says that it looks the disc's title up, and goes on without Redump's list after 20 seconds. The copy is checked once Loadout has the list.
- When the PC went off during a backup, the copy resumed later could miss a piece of the disc, though Loadout counted it as read. Now what was read is safely on the PC's disk before it counts. A copy that misses a piece doesn't match Redump, so **Back up again** is the cure there too.
- **Resume this disc** made an empty file and called it complete when the copy's file had been moved or deleted. It now says that the copy is gone.
- **Back up again** with Replace could lose the new copy while the earlier one was still being compressed. Both are kept then.
- A disc over 4 GB, backed up into a folder on a FAT32 drive, stopped with "is full. Make room on it", though FAT32 holds no file over 4 GB and no room helps. Loadout now says so before the copy starts, and to choose a folder on another drive. It says the same of a CHD whose ISO would be over 4 GB.
- A two-layer DVD could be installed without its second layer while it was copied, in a drive that doesn't tell the layers. It is now installed from the finished copy.
- A disc put in while the drive rested after a failed read could be read into the copy of the disc before it. It no longer is.
- A backup could stop with "Loadout may not write in the backup folder" because another program looked at one of its files for a moment. Loadout tries again now.
- An install from this page that fails says so in amber now, with why and what to press.
- When a copy couldn't be converted because its file was gone, Loadout still said that it was converting it. It says what went wrong now.
- In a small window, one long name in the list of copies pushed **Result** past its edge. The name is shortened there now, with the whole of it in its tooltip.
- While the first disc was copied, the text where the copies will be listed was cut off at its top, unless the window was large.

### The PS2's hard disk

- A power cut while a game was installed or removed could break the hard disk's list of games: OPL still played them, but Loadout could no longer list, install or remove any. Loadout Bay now finishes such a change when it next starts. For a list that broke with an earlier version, **Repair…** on PS2 Setup's Files tab says what it can bring back and asks before it changes anything.
- A power cut while a game was removed could cost its room for good. The game now stays in the list, and removing it again frees all of it.
- On a disk that Sony's HDD Browser or the original PSBBN reads, a game past the first 128 GB made them freeze. Games now go only in that part, and on a PSBBN Definitive disk only in the PS2's part. The free space shown counts only that part, and says so. Games already past it stay where they are, and Loadout says so once: to be rid of the freeze, remove them and install them again, as far as that part has room.
- The free space left out some of the room that removed games leave, up to a few GB.
- Installing a game on a disk with small partitions from other tools, such as 8 MB ones, could make Loadout Bay stop. The game goes where it fits now.
- One file the hard disk can't read made every other one in its partition look unreadable until the next Connect.
- When the disk couldn't say which partition OPL uses, artwork, settings and memory cards went into `+OPL`, where OPL might not look. Loadout now stops with the disk's error.

### Loadout Bay

- When the PC went off or lost the network during an install, Loadout Bay could hang until the PS2 was switched off and on. It gives up after about 30 seconds now and removes the unfinished game.
- The TV's picture could freeze during an install, and more rarely the install itself stood still, until the PS2 was switched off. That no longer happens.
- After more than 71 minutes, the controller could stop working on Loadout Bay's screen for up to an hour.
- START waits until the PS2 has finished writing.
- The TV cut the end off the line that says Loadout was disconnected because it was idle.
- An address the router gives late, as after a power cut, is taken without a restart, and the screen shows when the network cable is out.
- When a USB stick doesn't take an update of Loadout Bay, Loadout says that it was the stick, and the old Loadout Bay stays there. An update on a stick is no longer refused for want of room in OPL's partition.
- A PS2 that is switched off while Loadout waits for it is noticed within about 45 seconds. When it is on but Loadout Bay doesn't answer, Loadout says what to do.
- In the PCSX2 emulator, artwork and lists arrive many times faster.

### Updates

- **Cancel** in the update window also stops an update while its signature is checked, and an update that can't be saved says so.
