# Set up the PS2

This page covers the **PS2 Setup** page: what it reads from the PS2, its **OPL's settings** tab, its **Start-up menu** tab, restoring earlier settings, its **Memory cards** tab and its **Files** tab. Back to the [README](../README.md).

## What the page reads

The **PS2 Setup** page reads how the PS2 is set up:

- the launcher it starts with, such as Free HDBoot, FreeMcBoot or PS2BBL,
- the OPLs on it, each told by the version inside its file (such as OPL 1.2 beta 2271), also one Loadout didn't download or one under a name you gave it, and
- where OPL reads its settings from: the hard disk, a memory card or the USB stick.

Ctrl+Tab goes from tab to tab. If two pages need the PS2 at once, the second waits its turn and says so.

## OPL's settings tab

The **OPL's settings** tab changes OPL's settings from the PC.

- The start modes, in plain words with OPL's own names beside them as the TV shows them:
  - **USB games**, BDM Start Mode, for games on a USB stick or SD card (BDM is OPL's name for such drives);
  - **Hard disk games**, HDD (APA) Start Mode;
  - **Network games**, ETH Start Mode, for games shared from a PC;
  - **Apps**, Applications Start Mode, for OPL's Apps tab.

  One line says what Off, Manual and Auto do.
- The Default Menu OPL opens on.
- Remember Last Played Game.
- The BDM devices (iLink, MX4SIO, a hard disk a PC formatted).
- OPL's network settings and SMB share for ETH games, with an eye on the password box that shows the password while you check it.

It changes the file OPL really reads and names it, such as `conf_opl.cfg` on memory card 1, with why OPL reads that one.

### When OPL has no settings file yet

**Choose another place…** lets you pick where Save makes the file, among the places OPL would read it from: a memory card, the USB stick or the hard disk. Each comes with when OPL reads it, and Loadout's own choice is first, with why.

- The settings the tab shows stay as they are.
- Save's question lists each one that differs from OPL's own default there.
- A settings file that is already there is never moved.

## Start-up menu tab

The **Start-up menu** tab changes the menu the PS2 shows when it starts, in the file its launcher reads, such as `FREEHDB.CNF` on the hard disk.

For FreeMcBoot, Free HDBoot, FunTuna and OSDMenu, it renames the menu's items, puts them in another order, removes them, and adds:

- an app on the hard disk,
- the PS2's own menu,
- the disc,
- an item an older version of the menu had, or
- any other program on the PS2 by where it is.

For a program by its place, you give up to three paths, on a memory card, the USB stick or the hard disk, typed or pasted whole such as `mc0:/APPS/MYAPP.ELF`. Each is checked on the PS2 first, with what Loadout saw there for a path it doesn't find, and there is a link to the Apps page, where a program on this PC goes onto the PS2.

For PS2BBL, it chooses which app or program each button starts when you hold it as the PS2 starts.

Each item and button shows what it starts. A file that isn't in OPL's partition is shown with the partition it is in, such as "OPNPS2LD.ELF in PP.FHDB.APPS".

Only the menu's items, or PS2BBL's buttons, change; the launcher's other settings stay as they are. A menu's file can be up to 32 KB long, as much as Loadout Bay reads. All the start-up menus on the PS2 together can start up to 512 files; past that, Loadout says to remove an item first.

FreeMcBoot and Free HDBoot come with items for programs you may not have, such as ESR, and hide each until its program is there. They are grey in the list, and you can leave them. An item in amber starts another program that isn't on the PS2: remove it, or put the program back.

If OPL uses another partition than before and the menu still starts programs from the old one, a line above the list says how many. **Start them from +OPL2** beside it makes them start from the partition OPL uses, whatever its name, and keeps the old menu.

### Show details

**Show details** shows, read only, the selected item's lines as the file has them, with:

- whether each program it starts is there,
- the file's exact path,
- every place the launcher looks for its file and what Loadout found there, and
- the file's other settings.

## Saving and going back

Each save asks first and lists what changes. It keeps the old file on the PS2 and a dated copy on this PC, in `Settings` in the folder for **Files from the PS2**: `Documents\PS2 Files`, unless you change it in Settings.

- **Restore previous settings…** and **Restore previous menu…** bring back an earlier version, and list what the version you pick changes before you restore it. With more than one PS2, only those of the PS2 shown are listed.
- Restore previous settings… also works while the page has unsaved changes, and says it drops them.
- Settings that an OPL on the PS2 doesn't know stay as they are.
- No tab takes away the last way to start Loadout Bay.
- Changes are for the PS2 you made them on. Before Loadout goes to another PS2, it asks whether to save them, drop them or stay. If another PS2 has the first one's address as you save, nothing on it changes, and the page says so.

When nothing on the PS2 starts Loadout Bay yet, as when it runs only from the USB stick, the page offers to put it on the hard disk, where OPL's Apps tab starts it, as the Apps page does.

## Memory cards tab

Its third tab, **Memory cards**, shows the PS2's memory cards and the saves on them. It has its own page: [Saves and memory cards](memory-cards.md).

## Files tab

Its fourth tab, **Files**, shows what is on the PS2, as files and folders:

- the USB stick in the PS2, and both memory cards, each with its free room,
- the partitions on the hard disk that hold files, OPL's first. Those the PS2's own system and other programs keep are folded into one row and only read. Your games are counted there; they are on Installed Games.

Pick a place to open it. The first time, the tab opens on the USB stick, or on OPL's partition if there is no stick in the PS2.

- Double-click a folder, or press Enter on it, to open it. The arrow button, Backspace or Alt+Up goes up again, and each part of the path above the list opens its folder.
- Click a column's name to sort by it. Folders always come first. The USB stick doesn't tell when its files changed.
- A lock marks what Loadout only reads, and its tooltip says why.
- A line above the list tells what else there is to know, such as that a folder is a save, with a link to the tab that changes it.
- The folders Windows keeps on a USB stick for itself, `$RECYCLE.BIN` and `System Volume Information`, aren't listed.

### Copy, change and delete files

Select files or folders in the list, then use the buttons above it, a right-click, or the keys File Explorer has: F2 renames, Del deletes, and Ctrl+Shift+N makes a folder.

- **Copy to this PC…** copies them to a folder you pick. They stay on the PS2 too. If a file of the same name is in that folder, Loadout asks whether to replace it, keep both or skip it.
- **Add from this PC** copies files, or whole folders, into the folder shown. Loadout asks first if something there would be replaced, a name has characters the PS2 can't use, something can't be copied, a file matters to a PS2 program, or the copy to the USB stick takes two minutes or more. It always asks before it copies to a memory card. You can also drag files and folders here from File Explorer: onto a folder in the list, onto a place on the left, or anywhere else to copy them into the folder shown. The line under the list says where they go, or why they can't, such as while another copy runs. For a PS2 game, Loadout asks whether to install it instead, as OPL doesn't list a game that is only copied here; the USB stick's own `DVD` and `CD` folders, where OPL does look, are left out. A launcher's settings file can be 32 KB at most, as Loadout Bay reads no bigger one. The old version of a replaced file is kept, on the PS2 as a `.bak` file and on this PC, in `Replaced` in the folder for **Files from the PS2**. If the old files are big, you can keep them only on the PS2; this PC never gets a copy of one of 4 GB or more.
- **New folder…** makes a folder in the one shown.
- **Rename…** gives a file or folder another name. A memory card can't rename folders.
- **Restore…** brings back an earlier version of the file you select, from its `.bak` file on the PS2 or from a copy on this PC.
- **Delete…** copies what you select to this PC first, into `Deleted` in the folder for **Files from the PS2**, then deletes it from the PS2. The result names the folder. **Put it back**, beside the result, undoes it. From 1 GB, or 10 minutes of copying from the USB stick, you can choose to delete without a copy: then nothing brings the files back. A file of 4 GB or more can only be deleted that way. A damaged file that the PS2 can't read can't be copied either: Loadout names it and asks before it deletes it for good, after copying what else you selected. The result then says how many files have a copy. Memory cards and saves are never deleted without a copy, nor is a folder that holds one: that goes for everything in a `VMC` folder, for files such as `.ps2`, `.vmc`, `.psu` and `.srm`, for a `.bin` exactly as long as a memory card, as OPL's cards are, and for a save's folder with its `icon.sys`. The question names them, so you can delete the big files by themselves.

The PS2's USB ports are slow: 1 GB takes most of an hour. Loadout says how long a longer copy takes before it starts. Meanwhile it can't do anything else on the PS2, and it keeps this PC from going to sleep. **Cancel** stops it, and the files copied by then stay. When it's done, **Show on this PC** opens the folder the copies are in.

In **Settings**, **Files from the PS2** chooses another folder than `Documents\PS2 Files` for the copies Loadout makes before it deletes or replaces something on the PS2. New copies go there from then on. The older ones stay where they are, and **Put it back** and **Restore…** still find them. If you move them yourself, Loadout no longer finds them. A `.psu` file you copy from the PS2 straight into the folder for **Saves** shows up among the saves' backups.

If you close Loadout while it copies or deletes, it asks first and says what stays. Until you answer, nothing else is deleted or renamed, and no folder or partition is made or removed. A rename that has begun is finished first.

If Loadout runs as administrator, Windows doesn't let you drop files into it: use **Add from this PC**.

Loadout never deletes the last file that can start Loadout Bay. A save on a memory card can be copied to this PC here; the Memory cards tab deletes and restores it.

If you change the USB stick or memory card, or another PS2 answers, after the tab read it, Loadout changes nothing, says so and reads the folder again. A memory card has no serial number, so Loadout knows it by the files in the folder. Where these can't tell, as for **Put it back** after the card changed, the question says so.

If a change takes a file that you have unsaved changes for on the **OPL's settings** or **Start-up menu** tab, the question says that these changes go too.

### Make and remove partitions

You don't need a partition of your own for games or for OPL. One is useful for the files of other PS2 programs.

- **Make partition…**, in the menu beside HARD DISK, asks for a name and a size, and offers only the sizes that fit now. The new partition opens as soon as it is made.
- **Remove partition…**, in the same menu and in a partition's right-click menu, deletes a partition with everything in it. Loadout first looks through it, then says how many files it has, which items of a start-up menu stop working, and where the copies go. Its files are copied to this PC first, unless you choose to remove it without a copy. A partition with OPL's memory cards, or anything else that may hold saves, is always copied first.
- If the hard disk gives an error at a file or a memory card, no copy of it can be made. Loadout then names each one before it asks whether to remove the partition for good.
- Loadout keeps the partitions the PS2 and OPL need, those a start-up menu reads its settings or a driver from, and the last one that can start Loadout Bay. The menu says why.

Nothing brings a removed partition back, but its copies stay on this PC.

### Change the size of OPL's partition

OPL keeps its apps, artwork, game settings and memory cards in one partition, often of only 128 MB. **Change size…**, beside the free room of that partition, and **Change OPL's partition size…**, in its right-click menu, move OPL to a new one of another size. Your games stay where they are.

- The question offers the sizes that fit, and says what is copied and which start-up menus change. The one recommended has room for a memory card for each game that has none, where the hard disk allows it. The PS2 then makes the new partition, copies everything into it, compares every byte, and only then switches OPL to it. That takes some minutes: leave the PS2 on.
- **Cancel** stops it until OPL is switched, and removes the new partition again.
- If you close Loadout, or this PC goes off, the PS2 goes on by itself. Connect again later: Loadout says how it ended. While it still runs, **Show its progress** shows it.
- If the PS2 goes off meanwhile, connect again: Loadout clears that up first, and says how things are.
- If only the connection is lost, the PS2 goes on too. PS2 Setup then shows nothing of the PS2 until you connect again, as OPL may use the new partition by then. If anything else changed which partition OPL uses, Loadout writes no save, setting or artwork until you connect again, and says so.
- If the start-up menu still starts the programs in the old partition, **Finish** changes that and keeps the old menu. With **Leave it** it stays so, and everything works, but Loadout Bay's updates need room in the old partition then. **Finish** is then above the files of OPL's partition and in its right-click menu.
- If a change to a file in OPL's partition was cut short, answer its message at the top of the tab first. Until then OPL stays where it is, and **Finish** waits too.
- The old partition stays as a backup, right under OPL's. **Switch OPL back to +OPL…**, beside its free room, goes back to it. The saves made since then stay in the new partition, and are there again once you switch OPL to that one.
- A hard disk shared with a PC's partitions, as PSBBN Definitive makes it, can't do this, nor can OPL's files in a folder of another partition. **Change size…** then says why.

**Make OPL's partition bigger…** asks the same question. It stands beside a message on any page that a memory card, artwork, an app or a file had no room in OPL's partition, and on the Apps page once that is almost full. Every size it offers has room for what didn't fit. Cancel brings you back to the page you came from, as you left it, and the result has a link back there.

If it was an update of Loadout Bay that had no room, Loadout first starts the new Loadout Bay without saving it on the PS2, as only that one can change the size. It is saved in the bigger partition afterwards. If you cancel, it runs until the PS2 is switched off, and the PS2 then starts the old one from its menu as before. The **Apps** page says so meanwhile, and once there is room, **Save it on the PS2…** there saves the new one.

So far, changing the size has been tested only in the PCSX2 emulator, which can't show a start-up menu such as Free HDBoot's. So where the question says that a start-up menu changes, have another way to start the PS2 at hand first, such as a memory card with FreeMcBoot.

If the menu doesn't come up afterwards, or an item in it doesn't start:

1. Start the PS2 in that other way, and start Loadout Bay, as from the USB stick you used the first time.
2. In Loadout, connect, open PS2 Setup's **Start-up menu** tab, and choose **Restore previous menu…**. The old partition is still there, so the programs start from it as before.

### When OPL's setting is lost

A setting on the hard disk tells OPL which partition has its apps, artwork, game settings and memory cards. If you gave OPL another partition than `+OPL` and that setting is lost, as after a power cut, OPL looks in `+OPL` again and shows none of them, or older ones. The files are still there.

- Loadout says so when it connects. **Choose the partition…**, on each page and at the top of the Files tab, lists the partitions with OPL's files, the likeliest first, and writes the setting again. Do that before you start OPL. On a hard disk that may be shared with a PC, as PSBBN sets it up, Loadout can't write it and only says that it is lost.
- Until then, and while the hard disk can't read the setting, Loadout changes nothing in `+OPL`, as another partition may have the newer files. What has to wait says why. While the setting is lost, a partition with one of OPL's folders (`APPS`, `ART`, `CFG`, `VMC`) can't be removed either, nor can those folders be renamed or deleted, as the newest saves may be there. The Files tab says **Has OPL's files** beside each, and you can copy from them as ever. If the hard disk has no other partition for OPL, everything works as before; only partitions aren't made or removed while the setting can't be read.

### Remove OPL's old partition

If OPL was moved to a bigger partition, the old one stays as a backup. A week later at the earliest, Loadout offers once to remove it. **Remove partition…**, in its right-click menu, does it at any time. First check on the PS2 that your games find their saves: without the old partition, OPL can't be switched back.

- It can go only after Loadout has seen the PS2 start without it. The menu says what is still to do. Usually that is to switch the PS2 off and on, choose Loadout Bay in the first menu that comes up, before OPL, and connect. If a memory card starts your PS2, leave it in: Loadout sees only the menus that are in the PS2.
- If the new partition lies past the first 128 GB of the hard disk, Loadout also asks how you started Loadout Bay, as some start-up menus can't read that far. If you aren't sure, say so: then nothing is removed.
- The question names what only the old partition has, and the menu items that stop working. Loadout then copies its files to this PC, makes the start-up menus start everything from the new partition, looks at the PS2 once more, and only then removes the old one. Until that last step you can cancel, and the old partition is still whole. If a start-up menu was changed by then, Loadout says so, and **Restore previous menu…** puts it back.
- If the connection is lost just as the partition goes, the next Connect says that it is removed, with **Show on this PC** for the copy.
- Afterwards, **Restore previous menu…** says which versions of a menu are from before.

### Repair the list of games

If the PS2 goes off during an install or a delete, the hard disk's list of games can break: OPL may then show fewer games, and Loadout can't install or delete any. **Check it…** looks what is wrong. Where it can be mended safely, **Repair…** says what comes back and what may not, and asks before it changes anything. It mends only the list, never a game. Installed Games then reads the games again as you open it, also where it couldn't before. A list Loadout can't mend safely is left as it is.

If Installed Games can't read the games because the hard disk itself gives an error, **Open Files** beside its message leads here.

### Between the Files tab and the others

Right-click one file or folder in the list:

- **Copy PS2 path** copies where it is, as launchers' settings and wLaunchELF write it, such as `hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF`.
- **Add to the start-up menu…**, on a program (`.ELF`), adds it to the menu on the Start-up menu tab. Nothing changes on the PS2 until you save there.

**Show in Files** opens the Files tab the other way: with a right-click on the settings file's name on the OPL's settings tab, or on a menu's title on the Start-up menu tab, and beside a save's details on the Memory cards tab.

### What it reads, and when

The tab reads the PS2 only once you open it. Counting the free room of a USB stick can take a minute the first time; you can browse meanwhile. If the hard disk's list of games can't be read, choose **Check it…**: Loadout Bay looks what is wrong with it, which can take a few minutes on a big hard disk and changes nothing. If a copy to the PS2 was cut short, as when the PS2 went off, the old file is still there, and what had arrived of the new one shows as "Unfinished copy". If a change was cut short as a file took its name or was deleted, the tab says so above the places, with buttons to put the file back, check it or leave it as it is. After a delete that was cut short or stopped, **Put it back** sends only the files that are missing. The others stay as they are, unless you choose to replace them.

## Where the copies on this PC are

Loadout keeps its copies in three folders in Documents, unless you choose others in Settings:

- `PS2 Files` (**Files from the PS2**) has the PS2's files, in `Deleted`, `Replaced` and `Settings`.
- `PS2 Saves` (**Saves**) has saves and whole memory cards.
- `PS2 Backups` (**Disc copies**) has your copied discs.
