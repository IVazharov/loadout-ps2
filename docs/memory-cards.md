# Saves and memory cards

This page covers PS2 Setup's **Memory cards** tab: the cards it lists, what each button does with saves, backups, whole-card backups, and what happens when a change is cut short. Back to the [README](../README.md).

## The tab

PS2 Setup's **Memory cards** tab lists:

- the PS2's two memory cards,
- OPL's game cards on its hard disk and on a USB stick or SD card plugged into this PC,
- PCSX2's cards, its folder cards included, and
- the saves backed up on this PC.

This PC's cards show also while Loadout isn't connected to a PS2.

An OPL game card on the PS2's hard disk that no installed game uses says so, with what is on it ("3 saves · no game uses it"), under the title its game had when you removed it with Loadout.

### PCSX2's cards

PCSX2's cards are read while PCSX2 runs too.

- Those in its slots are only read then. Save your game and close PCSX2 to change them; the tab sees PCSX2 close within a couple of seconds.
- Those in no slot are changed as when PCSX2 is closed. Copy to… says to leave such a card out of PCSX2's slots until Loadout is done. This holds unless PCSX2 puts one in a slot or another program has its file open by then.
- A card in one of its slots that PCSX2 is using says so until PCSX2 is closed or you choose **Read it again**.
- A new card PCSX2 hasn't formatted offers **Format…**.

### The selected card and its saves

From Installed Games, **Show its saves** in a game's right-click menu opens this tab on the card that game saves to: its own on the PS2's hard disk, or the memory card in the PS2 that has a save of it.

The card you select shows what starts the PS2 from it, such as FreeMcBoot, its free room, and its saves as the PS2's browser names them. Each save has its game's cover, its own icon, its size and when it was saved. A click on Name, Size or Saved sorts them.

- **Find a save**, at the right end of the buttons over the list (or Ctrl+F), shows only the saves whose title, folder name or disc ID, such as SLUS-21005, holds each word you type, with or without accents and the ID's signs; Esc clears it, and Down or Enter goes to the first save shown. A save it hides is never selected, so Back up, Copy to…, Delete… and the others only take saves you can see.
- A right-click on a column's header, or **Columns** in the list's own menu, hides the covers or the icons, for shorter rows, and shows the saves' folder names. Loadout remembers it.
- Drag the card list's edge, or press Left and Right with the keyboard on it, to make it wider. Loadout keeps the width.
- The folders that start the PS2 or hold its own data, such as FreeMcBoot's, are listed last, under LOCKED, and Loadout never changes them.
- Under the list, SAVE DETAILS shows the save you select: its icon as the PS2's browser shows it, its game, its folder, and how many backups of it this PC has.

### Backups on this PC

Backups on this PC lists every save backed up, with the card it came from. It counts the whole cards backed up, which are listed under it in a group of their own, "WHOLE-CARD BACKUPS", folded until you open it.

### Drives and files

- A drive's card has **Eject**, which ejects its drive as Windows' own Eject does.
- The right-click menu of PCSX2's cards and a drive's cards has **Show in folder**, which shows the card's file, or a folder card's folder, in File Explorer.
- Their tooltips, in the list and on the card's name, give the card's full path, as a whole-card backup's do.

## Back up

Select saves and choose what to do with them.

**Back up** copies them to this PC, in `Documents\PS2 Saves`. A save a backup from that card already holds then counts as its newest backup, and isn't copied again.

## Copy and move

**Copy to…** puts saves on another card: a memory card in the PS2, an OPL game card or one of PCSX2's. For each save it lists whether it:

- is new there,
- replaces the one there (a newer one there is said first, with both times), or
- is there already.

It also says when they don't fit. A card it can't read now, such as the PS2's after it went off, is listed with why, while the others still take them.

The save's own game's OPL cards are listed first. Another game's OPL card says that the save's game won't see it there, and how Give memory cards… gives it a card of its own. Where only other games' cards could take the save, none is chosen until you choose one.

### Move

With "Delete them from memory card 1 once copied" ticked (the card they are on), the dialog says Move and the saves are moved: each is backed up to this PC, copied and checked, and only then deleted where it was. Saves the card picked has already, the same, are deleted where they were, after their backup.

## Add saves from files and export them

**Add from a file…**, or files dropped on the list, puts saves from this PC on a card, as save sites share them: .psu, .max, .cbs, .sps, .xps and .psv files.

**Export…**, in the list's right-click menu, saves the selected saves as .psu files where you choose. It works from any card, from Backups on this PC or from a whole-card backup.

- A save on this PC (PCSX2's cards, a drive's cards and the backups) can also be dragged from the list to File Explorer. The exception is one that may be incomplete or can't be read whole, which Loadout then names.
- File Explorer copies them on its own, so Loadout goes on while it asks about a file of the same name.
- An exported file is yours: Loadout doesn't count it as a backup.

## Restore and delete

**Restore…** puts an earlier backup of a save back on the card it came from. Each version is listed once, telling a backup from the save there by what they hold. It says so when the only other backup may be incomplete, which never goes back.

**Delete…** deletes saves from a card.

### Backed up first

Before anything on a card is deleted, replaced or formatted, Loadout backs it up to this PC and reads the backup back, so Backups on this PC and Restore… can bring it back. A card on this PC that changes meanwhile, as when PCSX2 saves to it while Loadout asks, is left as it is.

A save it can't read, so can't back up, is deleted only after a question of its own.

- On a card file or an OPL game card, whose whole-card backup is the card as it is, the question offers **Back up the whole card first**. For a save with a folder inside, it offers it also on a memory card in the PS2 and PCSX2's folder card.
- Loadout then asks again, saying the backup holds the save only once Loadout finds it there.
- When the backup before Format… couldn't read some saves, Loadout asks again before it formats.

### After a change

When it is done, the news has a link at its right:

- **Put it back** after one save was deleted,
- **Put them back** after several were (each from the backup the delete made, after one question),
- "Show memory card 2" (the card's name) after a copy or a move,
- **Open the backup** after a format,
- **Show in folder** after a whole-card backup or an export.

## Whole cards

**Back up the whole card** keeps a whole card as one .ps2 file, which PCSX2 can use as a memory card too. It is listed by its card and day, and its time when another of that card is from the same day. Copy to… puts its saves back on any card.

**Format…** empties a card after backing it up whole. Loadout never formats a card that starts the PS2, such as one with FreeMcBoot.

The files that start the PS2 are copied with a whole card but never changed, nor put on a card.

## Delete this card and Put it back

**Delete this card…**, in the right-click menu of OPL's game cards on the PS2's hard disk, and beside the name of one no game uses, makes room in OPL's partition. It says which game uses the card and which saves are on it, backs the whole card up, unless it's empty, then deletes it and takes it out of the games' OPL settings.

**Put it back**, in the news after it, undoes that. If there isn't room for it any more, Loadout offers to make OPL's partition bigger, or selects a card no game uses, to delete first. **Put it back…** on the card's whole-card backup does the same weeks later, for as long as the card isn't on the PS2.

Loadout points there when OPL's partition has no room for a new card, and after you remove a game whose card stays.

When Install replaces a game's memory card on the PS2 that holds saves, it backs the card up whole first.
When OPL's partition has no room for a game's card, Install's result and Give memory cards… say so, with **Make OPL's partition bigger…**, which [moves OPL to a bigger one](ps2-setup.md#change-the-size-of-opls-partition). Where Loadout can't do that, as on a hard disk shared with a PC's partitions, **Open Memory cards** is there instead when there is a card no game uses, and opens the tab with that one selected.

## FreeMcBoot set up for several PS2 models

On a memory card where FreeMcBoot is set up for several PS2 models (a multi-install), saves are added, copied, moved and deleted as on any card. FreeMcBoot's own folders stay as they are, among them the system-update folders, whose files the copies for each model share.

## Backups on this PC

On Backups on this PC:

- Copy to… copies the newest backup of each save, or for one save the backup you pick, newest first.
- Restore… puts one back on the card it came from, even a save no longer on it.
- **Delete backups…** deletes their backups for good.

**Keep a backup…**, in the right-click menu of a save that has backups, there and on its card, keeps one for good. Loadout deletes older backups of a save by itself, but never that one, until you stop keeping it or delete it.

## While Loadout works

While Loadout changes a card, PS2 Setup's status and the side rail say how far it has got.

- **Cancel** stops it after removing the save being copied.
- Closing Loadout then asks first. It waits while a card is formatted or a card file is written, or while a card is put back as it was when its change didn't go through, as the status says.
- If another PS2 has the address of the one whose cards you see, nothing on it is changed or backed up, and Loadout says so. **Connect again** looks for yours, and asks before it goes to the other one.
- While a game installs, the cards on this PC and Backups on this PC work as usual, and Copy to… lists the PS2's cards with why they have to wait.

## When a change is cut short

A drive taken out before Loadout changed its card is said to be taken out, with nothing changed on it.

If the PS2 goes off, the connection is lost, or a card or its drive is taken out while Loadout changes the card, Loadout checks it the next time it sees the card: at the next Connect, on any page, or as the drive is plugged in again. It puts the card back as it was where needed.

- OPL's game card gets its backup back, on the PS2 or on a drive. Closing Loadout meanwhile asks first.
- For a save on a memory card that may not be whole, or was only partly deleted, Loadout asks what to do with it. It says first when the save is still whole on the other memory card or backed up on this PC, where deleting the copy loses nothing.
- What you keep of it can be deleted or replaced later like any save.
- A save changed there since, as when a game saved again, or a card Loadout can't tell is the one it was changing, is left as it is.
- What such a cut leaves of a save is never put back on a card, from a whole-card backup either. The list says that it may be incomplete, and Back up and the automatic backup keep it apart, marked so, so it never pushes out a whole backup of the save.
- A change that was made in full before the connection was lost or the drive was taken out is said to have been made after all, and a save whose delete was, to be no longer on the card.

A card it can't put back, as its backup on this PC changed or is gone, or as a drive's card file or its VMC folder is gone, is only read, or listed as not whole, until you choose **Use the card as it is…**. On a memory card, **Leave it as it is…** stops Loadout checking a change to a save, or a format, that didn't finish at each Connect.

## Automatic backups

Loadout can back up the PS2's saves to this PC by itself. The first time it connects to a PS2 that holds saves, it asks once whether to back them up at each Connect. Loadout tells PS2s apart by a code made from the console's ID, never the ID itself.

After that, each time Loadout Bay was started again or a memory card was put in or swapped, it copies the saves that are new or changed, from the PS2's memory cards and OPL's game cards on its hard disk. It keeps the newest 5 versions of each save, one file each, and its first, with any you keep for good, in `Documents\PS2 Saves`.

- A save a backup there already holds, such as one copied to the other card or put back from a backup, isn't kept twice.
- Backups on this PC lists what it kept as soon as it is done.
- It only reads the cards and waits while you install games or change the PS2.
- The side rail shows how far it has got, and **Cancel** on PS2 Setup stops it.

**Show in Files**, beside a save's details and in its right-click menu, shows the save on PS2 Setup's Files tab, or for OPL's game cards on the PS2's hard disk the card's file.

In **Settings**, **Saves** chooses another folder and moves the backups there. **Automatic backups** turns them on or off for the PS2 Loadout connected to last, or, before it has met one, answers the question in advance.
