# PS2 Setup, part 2: Memory cards

Date: 2026-11-27, updated the same day after a builder check and a novice-persona UX review. Status: approved by the owner on 2026-11-27. Goes into 0.12.0.

This is project 3 of console control. It adds the **Memory cards** tab to the PS2 Setup page of project 2 (`docs/superpowers/specs/2026-11-27-ps2-setup-design.md`), and builds on project 1 (`docs/superpowers/specs/2026-11-26-console-control-design.md`): Loadout Bay's path commands, its never-brick guard, and Confirm writes. Neither is repeated here. The Files tab of project 4 (`docs/superpowers/specs/2026-11-27-ps2-files-design.md`) comes after it and shares a Core rule with it (see "In the Files tab").

The owner's answers of 2026-11-27 are binding: `.superpowers/sdd/2026-11-26-console-control-part-1/project-3-answers.md`, answers 1 to 10, and the answers to the novice-persona review, `novice-answers.md` (5, 6, 8 and 9 touch this tab). A later answer refines an earlier one: 6 refines the Format ruling in 5, 7 changes multi-install cards for ordinary saves, 8 and 9 settle the UX questions, 10 settles how OPL's cards on the hard disk are replaced, and novice answer 8 refines answer 2's "newest 5". The UX adviser's spec beside them (`project-3-ux-advice.md`) gives the tab and its texts. Where the two differ, the answers win. The adviser's builder checks (B1 to B12) are decided below, or listed under "Left to the builder". The builder check of this doc and the coordinator's rulings on it (`progress.md`, "Builder check project 3") and the novice review (`novice-ux-review.md`) are worked in: its wording, clutter and consistency fixes are applied, and anything bigger would be under "Open for the owner" at the end. These files sit in a folder git ignores, so every text the builder needs is in this document. "Calls I made" lists what none of them settled, so the owner can check each one.

## Intent and why

The owner, on 2026-11-26: "If the bay can't control everything on the console, including installations, then make it capable of this." Memory cards are the third of the four projects.

The owner chose all four uses (answer 1):

- **Back up** saves to this PC, one save or a whole card, and restore them.
- **Move saves** between a real card and the game's virtual card (OPL's card on the hard disk), both ways.
- **Add saves from the web** (`.psu`, `.max` and the like) to a real or a virtual card.
- **Browse and free room**: the saves with their sizes, and Delete after a question, with a backup kept on this PC first.

Today each of these takes the controller, the TV and the PS2's browser or wLaunchELF, one save at a time. OPL's virtual cards on the hard disk can't be opened on the PS2 at all, so a save made on a real card can't reach the game's OPL card, or come back. Loadout already makes those cards (Give memory cards… on Installed Games, and for drive installs), but it can't put a save on one. PCSX2 users move saves between the emulator and the console with outside tools, by hand.

## Goals

- The third tab of PS2 Setup, **"Memory cards"**, after "Start-up menu".
- **Every card in one list** (answer 3): the PS2's two memory cards and OPL's game cards on its hard disk, through Loadout Bay; OPL's and NHDDL's cards on a USB stick or SD card plugged into this PC; PCSX2's cards (`.ps2` files and folder cards); and the backups on this PC. The cards on this PC work without a PS2.
- **Each save shows two pictures** (answer 4): the game's cover, by the disc ID in the save's name, and to its right the save's own 3D icon, drawn as a still as the PS2 shows it. Then its name, size and date.
- **Actions**: Back up, Copy to… (whose "Delete them here once copied" moves the saves), Restore…, Delete…, Add from a file… (`.psu`, `.max`, `.cbs`, `.sps`, `.xps`), Back up the whole card, and Format….
- **The way back is called Restore**, as everywhere in Loadout (novice answer 9).
- **A checked backup on this PC before any delete, replace or format** (answer 5). Anything that holds saves is always backed up before it is deleted (novice answer 6): on this tab, in Installed Games' Give memory cards… when it replaces a card, and in the Files tab. A save goes in `Documents\PS2 Saves` as `.psu`, a whole card as `.ps2`.
- **Automatic backups, asked once per console** (answer 2): the newest 5 backups of each save and its first one, kept until deleted (novice answer 8). Whole-card backups stay until the user deletes them (answer 9).
- **A card write cut short is put right at the next Connect**: OPL's game card on the hard disk gets its backup back (answer 10), and a half-written save on a memory card is offered for deleting, never deleted unasked.
- **Boot parts are copied with the card and never changed**, moved, deleted or formatted.
- **Multi-install cards**: ordinary saves can be added, copied and deleted, with FreeMcBoot's own folders locked, once this is proven on such a card in PCSX2 (answer 7).
- **Format… on every card type**, behind a modal warning and a whole-card backup, refused only on a card that holds start-up files (answers 5, 6 and 8).

## Non-goals

- Making a new OPL card here. Installed Games' "Give memory cards…" does it, and the Copy to… note points there.
- SD2PSX and MemCard PRO cards (`.mcd` files on their SD cards), choosing the card such a device shows, POPStarter's PS1 cards, and PS1 cards in a slot.
- Renaming a save, or changing what is inside it.
- Copying a whole card image onto a memory card byte for byte. Copy to… with every save does it safely, without the card-bound start-up files.
- A portable PCSX2, or a PCSX2 folder set by hand (a later Settings row if people ask).
- Saving a save to a file of the user's choice, or in another format than `.psu`. "Show the backups" gives the `.psu` to drag anywhere.
- Animated icons. The icon is a still, as asked.
- Memory cards in a multitap's slots on the PS2. Loadout Bay sees slots 1 and 2 only. PCSX2's multitap cards are listed, as they are files.
- Raw page access to a real card, MagicGate, and installing or removing FreeMcBoot or any exploit. Never in scope.
- The USB stick's files and the other partitions (project 4, the Files tab). There a card's saves can only be copied to this PC; they are changed and deleted here (novice answer 5).

## Anti-goals (a failure even if it works)

- Any write that can stop the PS2 from starting. A boot part is never changed, moved, deleted or formatted, on any card type, and the guard refuses on its own whatever the PC sends.
- A save lost on a card. Nothing on a card is deleted, replaced or formatted before its backup on this PC is written and read back.
- A save lost on this PC. The first backup of each save stays until the user deletes it, and deleting backups says plainly when they are a save's only copies.
- A card left broken. Loadout never writes a card image it can't check from end to end, never frees a cluster that another file still uses, and puts right a write that was cut short.
- A half-written save that the PS2's browser shows as a good one, or one Loadout deletes without asking.
- A text that says a card write is whole or nothing. It isn't (below).
- A write to a PCSX2 card while PCSX2 runs.
- A launcher's program or OPL's settings on the PS2's memory cards changed or deleted from this tab without its question saying so. Those belong to the other two tabs; only Format can erase them, and its question names what stops working.
- A change that takes away the last way to start Loadout Bay.
- A read that changes anything on a card, dates included.
- The console's ID in Loadout's log, a question or a status.

## Constraints

- **Every change on a memory card is Confirm** (Task 7b: "Loadout asks before it changes a memory card."). Each write action asks one question, and its yes is the confirmed mark. Reads never ask.
- **A memory card has no rename** with the drivers Loadout Bay loads (`rom0:MCMAN` and `MCSERV`). A file "rename" is a copy and a delete; a folder rename is refused. A Confirm replace keeps `X.bak` by copying it, after checking that both fit (Task 7b, ruling Q1).
- **A card write isn't whole or nothing.** Loadout Bay replaces a card file by copying the old one to `.bak`, deleting it, then copying the new one to its name; a save is written file by file. A card taken out, or the PS2 switched off, in the middle leaves a file missing or short. No text on this tab says otherwise; "After a write that was cut short" says what the next Connect does.
- **Names on a card**: at most 31 bytes. Loadout Bay writes at most 26 today, so that `.part` fits, and makes names only from letters, digits, space and `_ . - + ( )`. With the shared foundation task (below), every name a card holds can be listed, read and deleted, written `%XX` on the wire.
- **Loadout Bay finds the console's setup once per connection.** A card swapped meanwhile is seen at the next connection.
- **Real cards are small and slow.** 8 MB, read and written through MCMAN. Their speed isn't measured yet (Task 10's open item).
- **OPL's partition is small.** 128 MiB as OPL makes it; the owner's has about 2.7 MB free (builder check). OPL's cards on the hard disk live there, at 8 to 64 MB each, so a change can't need room for a second copy (answer 10).
- **OPL's cards on a USB drive must stay in one piece** (unfragmented), or OPL can't use them. Loadout's drive cards are written that way today (`DriveMemoryCards`, `DriveCardResult.Runs`).
- **PCSX2 keeps its cards open while it runs.**
- **One executable.** No outside tool ships with Loadout, and every format is read in Loadout's own code.
- **No real games' saves in the public repo** (their icons are the publishers' art). Committed fixtures are synthetic (builder check).
- **Loadout's rules.** Version `0.12.0-dev.N` per executable change; README in the same commit as every user-visible change (ReadmeTests); public text tone; the owner does nothing by hand; an independent UX agent reviews the built tab from screenshots; the owner's console only with the owner's OK.

## Approaches considered

The owner settled what the tab does and left how it is done to me.

1. **One memory card engine in Loadout's Core for every virtual card, and Loadout Bay's card commands for real ones (chosen; my call).**
   - Core reads and writes the PS2 memory card file system: the superblock, the FAT, folders and files, in any size from 8 to 64 MB, with ECC (PCSX2's `.ps2` files) or without (OPL's `.bin` cards, Loadout's own included).
   - **OPL's game card on the PS2's hard disk** is listed by reading only its superblock, FAT and folder clusters through Loadout Bay, and read whole only to back it up or change it. A change is made on this PC and checked; then, by the owner's answer 10, the card is backed up whole on this PC, the old file is deleted, and the new one is written. No second copy needs room in OPL's partition. (This replaced the `.bak` the approach first kept.)
   - **Drive cards and PCSX2's cards** are files on this PC, changed the same way, with no PS2.
   - **Real cards** go through Loadout Bay's existing path commands (MCMAN), plus a new Format command (mcFormat through the guard) and the few changes listed under "Loadout Bay changes".
   - **Save files** (`.psu`, `.max`, `.cbs`, `.sps`, `.xps`) are read in Core, and `.psu` is written there. **The save's 3D icon** is parsed and drawn as a still in Core.
   - Why: one set of rules and one set of tests for every virtual card, and the PS2 side stays the guard's small surface.
2. **Loadout Bay mounts OPL's card files on the PS2** with a virtual card file system driver. Drive and PCSX2 cards would still need the same code on this PC, and the driver would add to what the never-brick guard has to cover. Not chosen.
3. **An outside tool** (such as mymc). Not one exe, its licence must be checked, and its upkeep isn't Loadout's. Not chosen.

## What the cards are

The facts the design rests on. Most come from the UX advice's section 0, checked against the code.

- **The card format.** 512-byte pages, two to a 1 KiB cluster, 16 pages to an erase block. A superblock ("Sony PS2 Memory Card Format 1.2.0.0"), indirect FAT clusters, the FAT, then the clusters files use; the last two erase blocks are MCMAN's backup blocks. Folder entries are 512 bytes, two to a cluster, with "." and ".." first. Times are kept in Japan time. `VmcImage` already writes an empty card this way.
- **ECC.** A `.ps2` file from PCSX2 keeps 16 spare bytes after each page (528-byte pages, so an 8 MB card is 8,650,752 bytes). OPL's `.bin` cards have none (8,388,608 bytes). The file's size tells which.
- **Sizes.** OPL's menu, and Loadout, make cards of 8, 16, 32 or 64 MB (`VmcImage.Sizes`). PCSX2 makes the same sizes. Sony's cards are 8 MB.
- **Through MCMAN** (Task 7b): a card's names are at most 31 bytes; a folder rename is refused; mcGetInfo says whether a card is there, its kind, whether it is formatted, its free clusters, and whether another card was put in since the last call.
- **What Loadout Bay's PATH_LIST gives** for a card entry: its name, file or folder, size, and modified time. Not its mode or its created time. **PATH_READ** takes an offset and a length (at most 64 KiB), so part of a file can be read.
- **OPL's cards** are named `<group>_<slot>`: `SLUS_210.05_0` for a game in no group, `XEBP_100.04_0` for a group (`OplVmcGroups`). On the PS2 they are in OPL's `VMC` folder in its partition. On a drive they are `VMC\<name>.bin`, and NHDDL's settings name the same files (`DriveMemoryCards`).
- **OPL writes into a card's sectors directly** while a game runs, not through the file system (builder check). If so, a card's file date doesn't change when a game saves.
- **PCSX2's settings** are in `Documents\PCSX2\inis\PCSX2.ini`. `[Folders] MemoryCards` is the card folder (`memcards`, under `Documents\PCSX2`, or a full path). `[MemoryCards] Slot1_Filename`, `Slot2_Filename` and the `Multitap…` keys say which card is in which slot. Folder cards are folders in the same place.
- **A save folder's name carries the disc ID.** `BASLUS-21005KH2S00` is `B`, a region letter, `SLUS-21005` (characters 3 to 12, so `SLUS_210.05`), then the game's own suffix. Folders not shaped like this have no disc ID.
- **A save's `icon.sys`** (964 bytes, magic `PS2D`) holds its title in Shift-JIS with the place its second line starts, the browser's background colours, three lights and the ambient light, and the names of its three icon files (list, copy, delete). Without `icon.sys`, the PS2's browser shows the folder as Corrupted Data.
- **A save's icon** (`.ico`) is a small 3D model: shapes of vertices with normals, texture coordinates and colours, an animation, and a 128 × 128 texture in 16-bit colour, run-length compressed in some icons.
- **Save files from the web**: `.psu` (EMS and wLaunchELF: one 512-byte header per entry, data padded to 1 KiB), `.max` (Action Replay Max: a header, then LZARI-compressed entries), `.cbs` (CodeBreaker: a header, then RC4-scrambled, zlib-compressed entries), `.sps` and `.xps` (SharkPort and X-Port: a header, then plain entries).
- **A multi-install** (research report, section 5): FreeMcBoot's installer writes 8 folder entries across the four `B?EXEC-SYSTEM` folders that share the same data clusters, plus `SYS-CONF/FMCBUINST.dat` or `uninstall.dat`. It also writes `SYS-CONF/*`, `BOOT/` (wLaunchELF) and `APPS/` (OPL). FreeMcBoot's own docs: "do not delete any of the B?EXEC-SYSTEM folders or any of the osd*.elf files", and multi-install "has proven to be capable of causing random corruptions". Loadout Bay finds the `.dat` file (`setup.c`) and makes the whole card read-only today (`guard.c`).
- **"Your System Configuration"** (`B?DATA-SYSTEM`) is the PS2's own play history. Almost every card a PS2 has used holds it. The guard keeps it Never; the PS2 writes it again whenever it plays a game.
- **What Loadout Bay keeps as `.bak`.** A delete of an ordinary save on a card keeps none: Loadout Bay keeps a backup only for what the place is, not for the card's own question (`paths_delete_class`). A delete of a VMC file in OPL's partition keeps none either. A replace keeps one for any file (`paths_replace`). A folder delete keeps, as `.bak`, every file in it that a launcher starts or that is a settings file, so such a folder stays (`paths_walk_delete`).

## The tab

### In the page

- The third tab: **"Memory cards"**, after "Start-up menu" (frame, project 2). Projects 2 and 4 are otherwise unchanged.
- **One change to the frame.** Project 2 hides the tabs while the page shows an empty state. Drive cards and PCSX2's cards need no PS2 (answer 3), so **the tabs now stay visible while not connected**. OPL's settings and Start-up menu show the frame's not-connected card (P1, P2, P4 or P7) inside the tab. Memory cards lists what this PC has. The page still opens on the last tab of the session, and on OPL's settings the first time.
- **No save bar.** Nothing on this tab waits to be saved. Each action asks its own question and runs at once. So this tab never shows the frame's unsaved-edits dot, and leaving the page while a card job runs doesn't ask (the job goes on).
- **Command bar**: Connect / Connect again, as on the frame. **Cancel** shows while a card job can be stopped: a read, a backup, a copy, an add or a delete; never a format, and never the one write of a card image.
- **Status**: the page's StatusPanel carries this tab's news.
- **Rail**: while a card job runs, the rail shows its line where it shows Install's activity, as a link to PS2 Setup's Memory cards tab (tooltip "Go to PS2 Setup"): "Backing up saves · 3 of 12", "Copying saves · 2 of 5", "Moving saves · 2 of 5", "Deleting saves · 1 of 2", "Adding saves · 1 of 2", "Formatting memory card 2".

```
PS2 SETUP                                                         FREE HDBOOT · OPL 1.2 BETA
[OPL's settings | Start-up menu | Memory cards]                               [Connect again]
┃ ✓ 2 saves copied to OPL's card for Kingdom Hearts II
┃   They're on memory card 1 as well.

 ON THE PS2                    MEMORY CARD 1                          Back up the whole card
▌Memory card 1                 FreeMcBoot starts the PS2 from this card · 12 saves ·
   3,412 KB free               3,412 KB free of 8,000 KB
  Memory card 2                [Back up] [Copy to…] [Restore…] [Delete…]  2 selected · 596 KB  [Add from a file…]
   No card                     ┌──────────────────────────────────────────────────────────────┐
 OPL'S GAME CARDS · 14       ⌄ │ Cover Icon  Name ▲                            Size     Saved  │
  Kingdom Hearts II            │ [cov] [ico] KINGDOM HEARTS II System Data    184 KB  27 Nov 2026│
   SLUS_210.05_0 · 7,910 KB    │             Kingdom Hearts II                                │
  Ratchet & Clank (3 games)    │ [cov] [ico] FINAL FANTASY X                  412 KB  12 Oct 2026│
   XEBP_100.04_0 · 7,200 KB    │ [▢]   [ico] OPL                                3 KB   2 Nov 2026│
 OPL'S GAME CARDS ON X:        │             OPL's settings                                   │
 (USBSTICK)                    │ LOCKED ────────────────────────────────────────────────────── │
  Kingdom Hearts II            │ [🔒]  [ico] Free McBoot                    1,520 KB   3 Mar 2012│
   SLUS_210.05_0 · 8,000 KB    │             FreeMcBoot, which starts the PS2                 │
 PCSX2'S CARDS                 │ [🔒]  [ico] Your System Configuration          5 KB  27 Nov 2026│
  Mcd001                       │             The PS2's own data, such as the games it played  │
   Slot 1 · 7,422 KB free      └──────────────────────────────────────────────────────────────┘
 ON THIS PC                    ┌ SAVE DETAILS ────────────────────────────────────────────────┐
  Backups on this PC           │ ┌──────┐ KINGDOM HEARTS II                                   │
   34 saves                    │ │ icon │ System Data                                         │
  Memory card 1, 2 Nov 2026    │ │ 96px │ Kingdom Hearts II · SLUS-21005                      │
   Whole card · 12 saves       │ └──────┘ 184 KB · saved 27 Nov 2026, 14:05                   │
                               │          5 backups on this PC, the newest saved 27 Nov 2026  │
                               │                               [Show the backups] [Restore…]  │
                               └──────────────────────────────────────────────────────────────┘
```

- Two columns. The **card list** on the left, 248 px wide, scrolls on its own. The **selected card** is on the right: its heading, toolbar, save list and SAVE DETAILS.
- A side-by-side "two cards" view was weighed and rejected by the adviser: at the window's 960 px minimum, half a pane can't hold the cover, the icon, a name and the size. Copy to… with a picker does the same in one dialog.
- The save list takes the spare height. SAVE DETAILS is docked under it at a fixed 176 px (Installed Games' panel), so the list doesn't jump when the selection changes.

### Reading

- **The page's one read** (project 2's) also reads, for this tab: each slot's card (CARD_INFO, new), each card's top folder, and every save's `icon.sys` (under 1 KB each); then a listing of OPL's `VMC` folder (names and sizes). Names, sizes and dates show at once.
- **Then, without blocking**, the shown card first: what OPL's game cards on the PS2 hold, then the save icons.
- **An OPL game card is listed without reading it whole** (builder check): Loadout reads its superblock, FAT and folder clusters at their offsets (PATH_READ at an offset), tens of KB per card, and each save's `icon.sys` and list icon the same way. The result is cached on this PC by the file's size and time. If OPL changes a card without changing its file's time (Left to the builder checks), the folder clusters are read at every read, as they hold each save's own time, and only what changed is read again. A card is read whole only to back it up or change it.
- **This PC's sources** (drives, PCSX2, the backups) are read when the tab opens, at F5 and at Connect again. A drive plugged in or out updates its group by itself, as the target picker does.
- **Every write action starts from a fresh connection** and reads the card's top folder again first, so a card swapped since the read is never written by an old listing (state M13).
- Rendered icons are cached on this PC by card, folder, and the icon file's size and date (B6).

### The card list

**Groups**, each heading in Text.Label and AppLabel:

| Group heading | Shows | Items |
|---|---|---|
| "ON THE PS2" | Always | Connected: "Memory card 1" and "Memory card 2", both always, even an empty slot. Not connected: one item, "The PS2". |
| "OPL'S GAME CARDS · 14", tooltip "The memory card OPL gives each game, on the PS2's hard disk." | Connected, and OPL's `VMC` folder holds `.bin` files | One per card |
| "OPL'S GAME CARDS ON X: (USBSTICK)" (the drive's letter and name), tooltip "The memory cards OPL and NHDDL give the games on this drive, plugged into this PC." | A removable drive plugged into this PC whose `VMC` folder holds `.bin` files; one group per drive | One per card |
| "PCSX2'S CARDS" | PCSX2's settings are found and its card folder holds at least one card | Every `.ps2` file and folder card in it |
| "ON THIS PC" | Always | "Backups on this PC", then one item per whole-card backup, newest first |

- The groups of OPL's game cards fold: a chevron at the right of the heading, open by default, remembered between sessions. A PS2 with 50 games has 50 cards, and folding keeps PCSX2 and ON THIS PC in reach.
- Within a group of OPL's game cards, items are sorted by the name shown.

**Item texts** (name on the first line, the detail muted on the second):

- **Memory card 1 / 2**: "3,412 KB free" (AppWarn below 100 KB; "Full" at 0); "No card"; "Not formatted"; "A PlayStation card"; "Can't be read"; "Reading…" with the small Spinner at its right. A multi-install card adds nothing once its saves can be changed (see "Multi-install cards"); until then, "3,412 KB free · only read".
- **The PS2** (not connected): "Not connected" (P1, P2), "Couldn't be reached" (P4) or "Needs a newer Loadout Bay" (P7).
- **An OPL game card**:
  - Name: the title of the installed game whose OPL settings name it. With several, the first title and " (3 games)". Otherwise the title Loadout knows for the disc ID in its name. Otherwise the group's installed titles, as above. Otherwise the card's name. A slot-2 card (`_1`) adds " (slot 2)".
  - Detail: "SLUS_210.05_0 · 7,910 KB free"; before its contents are read, "SLUS_210.05_0 · 8 MB"; "SLUS_210.05_0 · can't be read". The card's own name shows because OPL's game settings show it ("VMC Slot 1: SLUS_210.05_0").
- **A PCSX2 card**: the file or folder name without `.ps2`, as PCSX2's settings list it: "Mcd001". Detail: "Slot 1 · 7,422 KB free", "Multitap 1, slot 2 · …", "Not in a slot · …"; a folder card starts "Folder card · slot 2 · …". While PCSX2 runs, the detail ends " · PCSX2 is running".
- **ON THIS PC**: "Backups on this PC", detail "34 saves" or "None yet". A whole-card backup: "Memory card 1, 27 Nov 2026" (the card's name and the backup's date), detail "Whole card · 12 saves".

**Right-click menu on a card** (Shift+F10 or the Menu key too): "_Back up the whole card" and "_Format…" for any card; "_Eject" added for a drive's card; for a whole-card backup, "_Show in folder" and "_Delete this backup…". A disabled item shows its reason as a muted second line under its label, and in full as its tooltip (the refusal at the control).

**Selection**: on the first open, Memory card 1 when connected, otherwise the first item of a group from this PC, otherwise "The PS2". After that the selected card is kept for the session, and comes back after a read while it is still there. The list is a ListBox with the existing selection style: Up and Down move; Left and Right on a group heading fold and unfold it; Tab goes on to the toolbar and the save list.

### The card's heading

A heading (Text.Label, AppLabel) and one muted line (Text.Detail) under it. Link buttons (LinkButton, as the target bar's "Change…" and "Eject") at the heading's right.

| Card | Heading | Line | Links |
|---|---|---|---|
| A memory card | "MEMORY CARD 1" | "12 saves · 3,412 KB free of 8,000 KB". A launcher found on it goes first: "FreeMcBoot starts the PS2 from this card · " (or PS2BBL, OSDMenu, OpenTuna, FunTuna, FortuNa). A multi-install: "FreeMcBoot starts the PS2 from this card, set up for several PS2 models · 12 saves · …" | "Back up the whole card" |
| OPL's game card on the PS2 | "KINGDOM HEARTS II" | "OPL's card SLUS_210.05_0, on the PS2's hard disk · 3 saves · 7,910 KB free of 8,000 KB". Tooltip when shared: "Kingdom Hearts II, Kingdom Hearts II: Final Mix+ and 1 more game use it." | the same |
| OPL's game card on a drive | "KINGDOM HEARTS II" | "OPL's card SLUS_210.05_0, on USBSTICK (X:) · 3 saves · …" | the same, and "Eject" (the target bar's, with its tooltip) |
| A PCSX2 card | "MCD001" | "PCSX2's card in slot 1 · 3 saves · 7,422 KB free of 8,000 KB". While PCSX2 runs, in AppWarn: "PCSX2 is running, so Loadout only reads its cards. Close PCSX2 to change them." | the same |
| Backups on this PC | "BACKUPS ON THIS PC" | "34 saves · 61 backups · 12.4 MB in Documents\PS2 Saves" (the full path when the folder isn't under Documents) | "Open the folder" |
| A whole-card backup | "MEMORY CARD 1, 27 NOV 2026" | "A backup of the whole card, made 27 Nov 2026, 14:05 · 12 saves". It adds " before formatting", " before a change that didn't finish" or " before Give memory cards… replaced it" when Loadout made it for one of those. | "Show in folder" · "Delete this backup…" |

- "of 8,000 KB" shows when Loadout knows the card's size: always for a card image, and for a real card as Left to the builder says. Otherwise the line ends at "3,412 KB free".
- The multi-install line has the tooltip: "A FreeMcBoot multi-install: its files are shared between the copies for each PS2 model, so Loadout never changes FreeMcBoot's folders on this card. Saves can be added and deleted as on any card." Until the PCSX2 check passes, the line reads as the adviser gave it: "A FreeMcBoot multi-install, for several PS2 models, so Loadout only reads this card · 12 saves · …".
- Tooltips: "Back up the whole card": "Copies the whole card to this PC as one .ps2 file, which PCSX2 can also use as a memory card." "Format…" (in the right-click menu): "Erases the card and makes it an empty PS2 memory card, after backing up the whole card to this PC." "Open the folder" and "Show in folder": "Opens it in File Explorer."
- **Format… is in the card's right-click menu, not in the heading** (the novice review's clutter fix; it is still offered, one step away), and on the not-formatted card's empty state (M7). It is disabled on a card with start-up files, as "Format…" below says, with the reason under it.

### The save list

**Columns.** A ListView in the Installed Games drive list's look, with Extended selection.

| Header | Width | Content |
|---|---|---|
| "Cover" | 56, fixed | The game's cover, 36 × 48, by the disc ID in the folder name, fetched and cached as the Artwork page does (`ArtworkCache`). Without a disc ID or a cover: a plain card icon (a new IconCard geometry, AppLabel). A locked row: a lock (a new IconLock geometry, AppMuted), tooltip "Locked: the PS2 may not start without it." |
| "Icon" | 56, fixed | The save's own icon: `icon.sys`'s list icon, its first frame, from the PS2 browser's angle, 40 × 40 on a transparent ground. Until it is read: an empty square in AppDivider. Without one: nothing. |
| "Name" | fills | Line 1, Text.Cell: the save's name. Line 2, Text.Detail, AppMuted, only when it says something: the game's title, a locked row's reason, "OPL's settings", or a problem. |
| "Size" | auto, right-aligned, tabular figures | "184 KB": the room the save takes on the card, as the PS2 counts it (1 KB = 1,024 bytes) |
| "Saved" | auto | "27 Nov 2026": when the game last saved it (the folder's modified time), in this PC's time. Tooltip: "27 Nov 2026, 14:05". |

KB is used everywhere on this tab, for saves and free room alike, so "184 KB" and "380 KB free" compare without converting. That is how the PS2's browser counts too.

**The save's name.**

- Line 1: the title in its `icon.sys`, its two lines joined by a space, read as Shift-JIS, full-width letters made plain (NFKC), so "ＫＩＮＧＤＯＭ" reads "KINGDOM". Without an `icon.sys`: Loadout's title for the disc ID, else the folder name.
- Line 2: Loadout's title for the disc ID, only when line 1 doesn't already start with it (ignoring case and signs). So "FFX Save 01" can be found as Final Fantasy X.
- A folder with no `icon.sys`: line 2 in AppWarn, "The PS2's browser shows it as Corrupted Data". Such folders often fill a card.
- A save that can't be read: line 2 in AppWarn, "Can't be read: <short reason>".
- The folder name (`BASLUS-21005KH2S00`) shows only in SAVE DETAILS and in the row's tooltip. It is the save's real identity, and other tools use it. On a card image, the row's tooltip also lists the files in the save, with their sizes.

**"LOCKED": the never-write parts.** The folders on the never-write list (below) form a second group at the end of the list, under the heading "LOCKED", with the tooltip "The PS2 starts with these or keeps its own data in them, so Loadout never changes, moves or deletes them. They're copied to this PC with the card." Sorting applies inside each group; the locked group stays last. Each locked row has the lock in Cover, its own icon in Icon, its `icon.sys` title (or the name below) in Name, and a line 2 that says why:

- `B?EXEC-SYSTEM`: "FreeMcBoot, which starts the PS2" (or the launcher found: PS2BBL, OSDMenu); with none known, "Starts the PS2"
- `SYS-CONF`: "FreeMcBoot's settings and drivers · its menu is on the Start-up menu tab"; on a multi-install card, "FreeMcBoot's settings and drivers"
- `B?DATA-SYSTEM`: "The PS2's own data, such as the games it played"
- `B?EXEC-DVDPLAYER`: "The PS2's DVD player update"
- `OPENTUNA`, `BXEXEC-OPENTUNA`, `FORTUNA`, `BXEXEC-FUNTUNA`: "OpenTuna, which starts the PS2" / "FortuNa, which starts the PS2" / "FunTuna, which starts the PS2"
- An icon exploit's `BOOT`: "OpenTuna starts BOOT.ELF from it"
- `PS2BBL`: "PS2BBL's settings and drivers"
- OpenTuna's `APPS`: "OpenTuna's apps"
- On a multi-install card, `BOOT` and `APPS`: "Installed with FreeMcBoot, for several PS2 models"
- Anything else the guard refuses: the guard's reason

Locked rows can be selected, for Back up and to see their details. While one is in the selection, Copy to…, Restore… and Delete… are off, and the toolbar's middle says why: "Free McBoot must stay on this card as it is. Leave it out of the selection." (with the row's name). **Ctrl+A selects the saves only**, not the locked rows, so "select all, Delete…" just works.

**Folders the other tabs own** (my call; the adviser had Delete… and Move to… on them with an extra question item). These aren't Never, but on the PS2's memory cards they belong to PS2 Setup's other tabs:

- **The `OPL` folder** (OPL's settings). Line 2: "OPL's settings".
- **A folder holding a file a launcher's menu starts or loads**, such as `BOOT` with the `BOOT.ELF` FreeMcBoot's menu names. Line 2: "FreeMcBoot's menu starts BOOT.ELF from it".

On them, Back up and Copy to… work; **Delete… is off, and so is Copy to…'s "Delete them here once copied"**, with the reasons "OPL keeps its settings in this folder. The OPL's settings tab changes them." and "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first." Why: Loadout Bay keeps such files as `.bak` when their folder is deleted, so Delete couldn't free the folder; it would leave a folder without its `icon.sys`, which the browser shows as Corrupted Data, and OPL would go on picking that card for its settings. So no action on this tab can take away the last way to start Loadout Bay, except Format, which checks it (below). On drive and PCSX2 cards, and inside OPL's game cards, the `OPL` folder is an ordinary save; a launcher's folders there follow the launcher settings found on that card itself.

**Sorting, selection, keyboard.**

- Click the Name, Size or Saved header to sort (GameColumnSort); click again to reverse. The default is Name, A to Z, kept for the session.
- Extended selection: Shift and Ctrl clicks, Ctrl+A (saves only), Del is Delete…, Insert is Add from a file…, Ctrl+C copies the rows' text (the Apps page's ListRows_OnCopy). Shift+F10 opens the context menu.
- Context menu: "_Back up", "_Copy to…", "_Restore…", a separator, "_Delete…" (Del), a separator, "Select _all" (Ctrl+A). Its items follow the toolbar's on and off states.
- Dropping save files from File Explorer on the list is Add from a file… with those files.
- Empty list text: a card, "No saves on memory card 2. Copy some here from another card, or choose Add from a file…."; Backups on this PC, "No backups yet. Back up copies saves here."

### Toolbar and SAVE DETAILS

**Toolbar** under the heading: plain buttons, disabled, never hidden, so nothing jumps. Four buttons on the left (the novice review merged Move to… into Copy to…).

| Source | Left | Middle (muted) | Right |
|---|---|---|---|
| Any card | "_Back up", "_Copy to…", "_Restore…", "_Delete…" | "2 selected · 596 KB" while more than one is selected; or why a button is off | "_Add from a file…" |
| Backups on this PC | "_Restore…", "_Copy to…", "Delete _backups…" | "2 selected" | (none) |
| A whole-card backup | "_Copy to…" | as above | (none) |

Tooltips:

- Back up: "Copies the selected saves to this PC now. A save that hasn't changed since its last backup isn't copied again."
- Copy to…: "Copies the selected saves to another card: a memory card in the PS2, an OPL game card or a PCSX2 card. To move them, tick "Delete them here once copied" in its dialog."
- Restore…: "Puts an earlier backup of the save back on the card it came from." Disabled with several selected: "Select one save to choose which backup goes back."; with no backup that differs: "No backup of this save differs from the one on the card."
- Delete…: "Deletes the selected saves from this card, after backing them up to this PC."
- Add from a file…: "Puts PS2 saves from this PC on this card: .psu, .max, .cbs, .sps or .xps files, as save sites share them. Dropping the files on the list does the same."

**The reason beside the control.** When a button is off for the card or the selection, its reason shows in the toolbar's middle, muted (AppWarn when the whole card can't be changed), in place of the count, and as the button's tooltip. When a whole card can't be changed, Delete…, Restore…, Add from a file… and Copy to…'s delete box are all off, with one reason:

- PCSX2 running: "Close PCSX2 first: it keeps its memory cards open while it runs."
- A multi-install card before the PCSX2 check passes, or a card image whose check failed: "Loadout only reads this card: it holds a FreeMcBoot multi-install, for several PS2 models." / "Loadout only reads this card: its files don't add up, so changing it could lose saves."
- The saves folder can't be opened (M20): "Loadout can't keep backups on this PC: choose a saves folder in Settings."

**SAVE DETAILS** (heading "SAVE DETAILS"; a 176 px panel like GAME DETAILS):

- **One save**: on the left, the save's icon at 96 × 96 over the background colours its `icon.sys` gives (the PS2 browser's look). On the right: the title's first line; its second line; muted "Kingdom Hearts II · SLUS-21005" (when known); muted "184 KB · saved 27 Nov 2026, 14:05 · folder BASLUS-21005KH2S00"; muted "5 backups on this PC, the newest saved 27 Nov 2026, 14:05", or "No backup on this PC yet." Buttons at the bottom right: "Show the backups" (opens File Explorer at the backups, the newest selected; shown when there is one), then "Restore…" (shown when a backup differs from the save on the card). Once the Files tab is built, a save on a real card also gets "Show in Files", which opens the Files tab at the save's folder.
- **A locked row**: its reason in full: "FreeMcBoot starts the PS2 from this card, so Loadout never changes, moves or deletes it. It's copied to this PC with the card." The backups line and "Show the backups" stay. On a multi-install card, `BOOT` and `APPS`: "FreeMcBoot's installer put this folder on the card for several PS2 models, so Loadout never changes, moves or deletes it. It's copied to this PC with the card."
- **Several selected**: "3 saves · 596 KB". Muted: "Back up, Copy to… and Delete… work on all of them."
- **None selected**: muted "Select a save to see it here."
- **Backups on this PC, one save**: as above, with "From memory card 1 of the PS2" (or "From OPL's card for Kingdom Hearts II", "From PCSX2's Mcd001", "From a card Loadout doesn't know") in place of the folder line.

## How each card is changed

### One engine for every card image

Core gets a memory card engine (Left to the builder names it). It:

- **Reads** a card image of any size from 8 to 64 MB, with or without ECC: the superblock, the FAT, folders, files, modes and both times. It can list a card from its superblock, FAT and folder clusters alone, read at their offsets.
- **Checks** a card from end to end before it changes anything: every chain ends, no cluster is in two chains, sizes match their chains, the free count adds up, and the bad-block list is kept. A card that fails is only read, with the "files don't add up" lines. The one allowed exception is a multi-install's shared clusters, only between the files of FreeMcBoot's folders (see "Multi-install cards").
- **Writes** saves as MCMAN does: it makes the folder with "." and "..", takes free clusters, writes each file, sets modes and times, and updates the parent folder. It never frees a cluster another entry still uses. ECC is computed for every page it changes in a `.ps2` file.
- **Formats** an image to an empty card of the same size and layout, ECC kept (`VmcImage.Create` for a card without ECC; the same layout with ECC for a `.ps2`).
- **Builds** a `.ps2` image, with ECC, from a list of folders and files: for a whole-card backup of a real card, and of an OPL game card, so PCSX2 opens every whole-card backup.

Every change is made on a working copy in memory, then checked again: the result reads back, every entry not changed is the same, byte for byte, and every save written reads back the same as its source. Only then is it written to the card, once.

### Real memory cards, through Loadout Bay

Loadout Bay changes the card file by file, after the question.

- **Writing a save**: make the folder (PATH_MKDIR); write each file but `icon.sys` with the new "new card file" flag (below), so it goes straight to its name, with no `.part` and no `.bak`; write `icon.sys` last (B4); set each file's times and mode, then the folder's (PATH_SETINFO, new). Until `icon.sys` is there, the PS2's browser shows a half-written save as Corrupted Data, never as a good save.
- **Checking it**: list the folder and read every file back, and compare them with the source by SHA-256. A Copy to… with "Delete them here once copied" deletes nothing at its source before this check passes.
- **Replacing a save** (Copy to…, Add or Restore… onto a save of the same folder name): its backup on this PC is written and read back first; then the old folder is deleted (an ordinary save, so Loadout Bay keeps no `.bak`); then the new one is written as above. Between the delete and the end of the write the card has neither; this PC has both. So no file on a card is ever written over, and the card keeps no `.bak` in a save (B2).
- **On Cancel or a failed write while still connected**, Loadout Bay removes the file it was writing, and Loadout deletes the half-written folder at once, as part of the job the user said yes to. **After a lost connection or the PS2 going off**, nothing is deleted unasked: the next Connect asks (see "After a write that was cut short").
- **Room**: a save needs its files' clusters (each file rounded up to 1 KB) and its folder's entries, as the PS2 counts it, and one cluster more, as Loadout Bay's room rule asks. With the new flag nothing is written twice, so the room is the save's own.
- **Dates**: files and folders get the times of the save they come from. If mcSetFileInfo doesn't work with `rom0:MCSERV`, see Left to the builder.

### OPL's game cards on the PS2's hard disk

By the owner's answer 10, "Copy on PC, then replace":

1. The card is read whole (PATH_READ of `VMC/<name>.bin` in OPL's partition) and changed by the engine on this PC, then checked.
2. The card as it was is backed up whole on this PC and read back. Its job record goes into `data\loadout.sqlite`: the console, the card's name, the old image's SHA-256 and the new one's.
3. The old file is deleted (PATH_DELETE with the confirmed mark; a VMC isn't a protected place, so Loadout Bay keeps no `.bak`).
4. The new file is written (PATH_WRITE and PATH_COMMIT with the confirmed mark), in the room the old one freed. No extra room is needed.
5. Loadout reads it back and compares its SHA-256 with what it sent. If it differs, Loadout puts the backup back at once, the same way, and says so.
6. The whole-card backup from step 2 is deleted, and the job record closed. The saves the job changed keep their own backups.

- A whole job, five saves or one, is one write.
- The question and the busy line say "Leave the PS2 on until Loadout says it's done.", as between steps 3 and 5 the card isn't on the PS2 whole.
- The write is the same kind of write as Give memory cards… makes today, so OPL uses the card as before. The PCSX2 check starts the game in OPL with the changed card and loads the save.

### Cards on this PC

- **OPL's and NHDDL's cards on a drive** are written **in place**: the engine writes only the pages it changed, into the same file, so the file keeps its clusters and stays in one piece for OPL. Before writing, the card is backed up whole in Loadout's data folder, with a job record. After the pages are flushed and read back, the backup is deleted. The in-place write takes seconds and has no Cancel.
- **PCSX2's `.ps2` files** are written to a new file beside the card, then swapped in for it (File.Replace), so a failure leaves the old card as it was, and only a leftover new file to delete. Only while PCSX2 isn't running, checked again just before the swap.
- **PCSX2's folder cards** are written as PCSX2 lays them out: real folders and files, its `_pcsx2_superblock`, and an `_pcsx2_index` in each folder for times and order (Left to the builder checks the layout against PCSX2's own).

### After a write that was cut short

A card write isn't whole or nothing, so every write job keeps a record in `data\loadout.sqlite` until it is done: the card, what was being written or deleted, and what it should look like after. The next time Loadout sees that card, it puts things right, as project 5's Finish… does for a move.

- **OPL's game card on the PS2's hard disk** (answer 10): at the next Connect to that PS2, before anything else is written to OPL's partition, Loadout looks at the card's file. If it is the new image whole, the job is done. If it is the old image, nothing had changed. If it is missing, or matches neither, Loadout puts the whole-card backup back (deleting a broken file first; the job record proves it was Loadout's half-write) and says so in a Warn status. No question: the user's yes covered the job, and the backup is what the card held before it.
- **OPL's and NHDDL's cards on a drive**: the same, when the drive is plugged in again, the backup written back in place.
- **PCSX2's cards**: nothing to put right; a leftover new file is deleted.
- **A memory card** (builder check: never an unasked card delete after a lost connection): at the next Connect, a save the job was writing is matched by slot and by its folder's listing. If it is whole, the job is done. If it isn't, a question asks after the read, on whatever page did the Connect: "Delete it" or "Keep it", Keep the default; when the job was replacing a save, the first button is "Delete it and restore the one before". A save the job was deleting that is only partly gone gets "Restore it" (the default) or "Finish deleting it". A format that was cut short shows the card as it now is (often M7) and says where its backup is. The texts are in Appendix B.
- A card that isn't there (another card in the slot, the drive not plugged in) keeps its record until it is seen again. Whole-card backups made for a job stay under ON THIS PC while its record is open, with " before a change that didn't finish".

## Never-write parts, and what else the tab leaves alone

**One list for every card type**, the guard's list on cards as project 1 and Task 7b set it:

- every `B?EXEC-SYSTEM`, `B?EXEC-DVDPLAYER` and `B?DATA-SYSTEM`;
- in `SYS-CONF`: its drivers (`.IRX`), `.dat` files, programs (`.ELF`) and `osdsys.bin`;
- `PS2BBL/*.IRX`;
- `OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA`, `BXEXEC-FUNTUNA`;
- an icon exploit's payload (`BOOT/BOOT.ELF` and the rest of `BOOT` on such a card);
- the original OpenTuna's `APPS/ULE.ELF` and `APPS/OPNPS2LD.ELF`;
- any IRX a launcher's settings name;
- on a multi-install card, FreeMcBoot's folders as "Multi-install cards" lists them.

Rules:

- **The tab mirrors the guard** (B10). Locked rows, Format's refusal, "left out" items and read-only cards are all known before anything is sent. One set of rules in Core serves every card type, and the Files tab uses the same rule for a card's top folders. For the PS2's cards it uses the console's setup from CONSOLE_INFO (both cards, the stick, the hard disk); for a card image it reads the launcher settings found on that card itself. Loadout Bay still refuses on its own whatever the PC sends.
- **Locked parts are read and copied with the card**, by Back up, by the automatic backup and by whole-card backups. Reading never changes them, their dates included.
- **Locked parts are never put on a card.** Copy to…, Add and Restore… leave them out, with the item "OPENTUNA · left out: Loadout never puts files that start the PS2 on a card".
- **A save that would land on a launcher's file on the target is left out**: a file a launcher on the PS2 starts or loads, such as `BOOT/BOOT.ELF` when FreeMcBoot's menu names it. Item: "BOOT · left out: FreeMcBoot's menu starts BOOT.ELF from this folder on memory card 1".
- **An `OPL` folder is left out when its target is a memory card in the PS2**, as it would change which settings OPL reads. Item: "OPL · left out: OPL's settings on the PS2's memory cards are set on the OPL's settings tab".
- **A save Loadout Bay can't write by name** (a character outside the names it makes) is left out: "<name> · left out: Loadout Bay can't write a save named BASLUS-21005KINGDOM#2". Such a save can still be listed, backed up and deleted, through the shared foundation's `%XX` names.

## Multi-install cards

Answer 7 changes project 1's "a multi-install card is read-only", for ordinary saves only.

- **Ordinary saves** on a FreeMcBoot multi-install card can be added, copied to and from it, moved and deleted, as on any card, each after its question.
- **FreeMcBoot's own folders stay Never**: every `B?EXEC-*` and `B?DATA-SYSTEM` (already on the list), and the folders its installer writes, `SYS-CONF`, `BOOT` and `APPS`, whole. Files at the card's root stay Never too. OPL's settings files there stay read-only, as project 2's O10 says.
- **Format stays refused**: FreeMcBoot is on the card.
- **On a card image**, the engine finds a multi-install by its `.dat` file and by its shared clusters. Shared clusters anywhere outside FreeMcBoot's folders make the card read-only: "Loadout only reads this card: its files don't add up, so changing it could lose saves."
- **The gate.** It is enabled only once proven in PCSX2, on a card that FreeMcBoot's own installer made in multi-install mode (Testing). If FreeMcBoot no longer starts, or any shared entry changed, the guard keeps the whole card read-only as today; the read-only texts above stay; and the owner is told before anything else is done.

## Actions

The texts of every question and news line are in Appendix B; the states in Appendix A. Sentence names for cards, used in every text: "memory card 1"; "OPL's card for Kingdom Hearts II" (with " on USBSTICK (X:)" for a drive); "PCSX2's Mcd001". A sentence starts with a capital letter. Every question and busy line for a write to a memory card says "Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; for OPL's game card on the hard disk, "Leave the PS2 on until Loadout says it's done."

### Back up

- No question: it only reads. Each selected save goes to this PC as `.psu` (below), unless its newest backup is the same.
- "The same" means the same folder name and the same SHA-256 over its files' names, sizes and bytes, in name order. Times and modes don't count, so a copy that carries the time it was made counts as the same save.

### Back up the whole card

- No question. The card goes to `Documents\PS2 Saves\Whole cards` as one `.ps2` file with ECC, which PCSX2 opens. Locked parts are read and copied with the rest.
- A card image (OPL's, PCSX2's) is copied as it is, with ECC added when it has none.
- A real card is rebuilt from its files: every folder and file, with its mode and modified time from the listing (the created time is the modified time). It is an 8 MB card unless its files don't fit, as when a multi-install's shared files are read once for each name; then it is the smallest of 16, 32 or 64 MB that holds them. PCSX2 opens all four sizes.
- The new backup appears under ON THIS PC.

### Copy to… (and moving)

- A QuestionDialog with a Picker "To": one option per card but the source. The order: the memory cards, then the OPL game cards of the selected saves' game, then the other OPL game cards on the PS2, then those on drives, then PCSX2's. A card that can't take them is still listed, with why ("Memory card 1 · only read", "Mcd001 · PCSX2 is running"), so nobody wonders where it went.
- **Default**: the card last copied to in this session. Else, when every selected save is of one game that has its own OPL game card on the PS2, that card (the owner's "real card to the game's virtual card"). Else memory card 1, or the first card that can take them.
- **A CheckBox "Delete them here once copied (a backup stays on this PC)"**, off each time the dialog opens. Ticked, the saves are moved: each is backed up to this PC, written and checked on the target, and only then deleted at the source. It is disabled, with its reason under it, when the source can't be changed, for a folder another tab owns, and from Backups on this PC or a whole-card backup (it isn't shown there).
- **Items** for the option picked, one per save: new, "replaces the one there", "already there, the same" (skipped), or "left out" with the reason.
- **Note** for the option picked: whether they fit, the card to leave in the PS2, what is replaced and whether the one there was saved later, and whether the card can be changed at all.
- **Kind**: Question with Copy the default; Warn with Cancel the default when something is replaced or the box is ticked, as for Add.
- A replace backs up the save it replaces to this PC first. From Backups on this PC, the newest backup of each save is used.
- Locked rows in the selection turn it off (above).

### Add from a file…

- A file dialog ("PS2 saves (*.psu, *.max, *.cbs, *.sps, *.xps)"), several files at once, or files dropped on the list.
- Each file is read in Core: `.psu`, `.max` (LZARI), `.cbs` (RC4, then zlib), `.sps` and `.xps`. A file with names over 31 bytes, a path that leaves its folder, or entries that don't add up isn't a save Loadout can read.
- Room is checked first, so no question opens when they don't fit (a Warn message instead). A replace makes Kind Warn with Cancel the default and "Add and replace".

### Delete…

- A Warn question with Cancel the default (nothing is lost). Each save is backed up to this PC and read back, then deleted. The news says how much is free now.
- **A save that can't be read**, so no backup is possible, gets a separate question (Kind Warn, Destructive, "Delete for good"). Readable saves in the same selection follow the normal question first.

### Restore…

- From the toolbar with one save selected, from SAVE DETAILS, or from Backups on this PC for a save no longer on its card. A Picker "Backup", newest first, the save's first backup last; the default is the newest backup that differs from the save on the card.
- It goes back to the card it was backed up from. The one there now is backed up to this PC first. With the source unknown, Restore… is off ("Loadout doesn't know which card this came from: use Copy to…."); with the card not here, the option is off with the note.

### Format…

**The refusal rule** (answers 5 and 6, my ruling as refined): Format… is refused only on a card that holds start-up files:

- FreeMcBoot, OpenTuna, FortuNa, FunTuna, PS2BBL or OSDMenu, or an icon exploit: any `B?EXEC-SYSTEM`; any launcher settings file found on the card (`SYS-CONF/FREEMCB.CNF`, `PS2BBL.INI`, `OSDMENU.CNF`, `BOOT/CONFIG.INI`, `BOOT/FUNTUNA.CNF`); `SYS-CONF`'s drivers, programs, `.dat` files and `osdsys.bin`; the `PS2BBL` folder; `OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA`, `BXEXEC-FUNTUNA`; ProtoPwn's file; and any program in those folders.
- A multi-install (FreeMcBoot is on it).
- `B?EXEC-DVDPLAYER`, the PS2's DVD player update, which the PS2 starts from the card and which can't be made again without its disc (my call: the owner's list didn't name it).
- **"Your System Configuration" doesn't stop it** (answer 6). A card with saves and `B?DATA-SYSTEM` holding only the PS2's play history is formatted after the warning and a whole-card backup. Its question names it: "Your System Configuration · 5 KB · the PS2 makes it again when it plays a game".
- **Project 2's refuse rule applies** (B12): Format is refused when the card holds the last way to start Loadout Bay, worked out on the PS2 as it would be with the card empty. Such as a card whose `OPL` folder holds the settings that keep OPL's Apps tab on, or whose folder FreeMcBoot's menu starts Loadout Bay from.
- **A card Loadout can't be sure of**: its top folder can't be listed. An unformatted card can be formatted, as it holds nothing the PS2 could start. A PS1 card never.
- Otherwise: the modal warning (Kind Warn, Destructive), a whole-card backup to this PC first, and the format only once that backup is complete and read back.
- Folders other tabs own (the `OPL` folder, a launcher's folder) don't stop it; the question names what stops working: "FreeMcBoot's menu item "wLaunchELF" won't start any more." / "OPL then reads its settings from the hard disk, or uses its own."
- The refusal shows at the control: the right-click menu's Format… is disabled with its reason under it.

**Every card type** (answer 8): the same warning and whole-card backup.

- A real card: the new CARD_FORMAT command (mcFormat through the guard), with the confirmed mark. Loadout Bay checks the refusal rule again on its own, on a fresh listing of the card's top folder.
- OPL's game card on the PS2: the engine makes an empty card of the same size, written as answer 10 says (delete, then write). The card keeps its name and size, so OPL goes on using it.
- A drive card: the same, written in place. A PCSX2 card: the same, only while PCSX2 is closed.
- **Some saves can't be read during the backup**: nothing is formatted yet, and a second question asks ("Format anyway").
- No Cancel while it formats.

### Backups on this PC and whole-card backups

- **Backups on this PC** lists every save Loadout has a backup of, by its newest backup, saves deleted from their cards included. Line 2: "From memory card 1 · 5 backups". Locked parts copied with a card show there too, under LOCKED, and can be copied nowhere.
- **Delete backups…** deletes the backups of the selected saves from this PC for good, after a Destructive question with "Delete for good". The question says plainly when a save isn't on its card any more, so these are its only copies.
- **A whole-card backup** opens like a card: its saves, read-only. Copy to… puts them on any card, which is how a card comes back after Format. Locked parts are never put back.
- **Delete this backup…** deletes the `.ps2` file for good, after a Destructive question that says when it is the only copy of what a card held before a format.

## Backups on this PC: the folder and what is kept

```
Documents\PS2 Saves\
  Kingdom Hearts II\
    BASLUS-21005KH2S00 · 2026-11-27 14.05.psu
    BASLUS-21005KH2S00 · 2026-11-20 21.30.psu
  Final Fantasy X\
    BASLUS-20312FFX001 · 2026-10-12 19.02.psu
  Whole cards\
    Memory card 1 · 2026-11-27 14.05.ps2
    OPL SLUS_210.05_0 · 2026-11-02 10.11.ps2
    PCSX2 Mcd001 · 2026-11-03 09.40.ps2
```

- **One folder per game**, named by Loadout's title for the disc ID; otherwise the `icon.sys` title, else the save's folder name; cleaned of characters Windows can't use.
- **A save's backup** is named by the save's folder and when the game saved it (not when the backup was made), as `.psu`, which PCSX2-era tools and save sites read. Two different backups with the same time get " (2)".
- **Whole cards are `.ps2`**, with ECC, so PCSX2 opens them.
- **Which card a backup came from** is kept in `data\loadout.sqlite`: the console (by its ID) and the slot for a memory card; the console and the card's name for OPL's game cards on the PS2; the drive and the card's name for a drive card; the card's file for PCSX2. The files alone still list in Backups on this PC, as "From a card Loadout doesn't know", and Copy to… works for them.
- **The newest 5 backups of each save, and its first** (novice answer 8, refining answer 2), per card it came from. A new backup deletes the oldest one beyond those six; the first backup is never trimmed. A backup made before a delete, move, replace or format counts like any other. A save no longer on any card gets no new backups, so its backups are never trimmed.
- **Whole-card backups stay until the user deletes them** (answer 9). Only Delete this backup… removes one. Those Loadout makes on its own (before a format, before Give memory cards… replaces a card, a change that didn't finish) are listed and kept the same way; the one a job makes for itself (answer 10's step 2, a drive card's in-place write) is deleted when the job is done.
- **The folder** is set in Settings (below). The default is `Documents\PS2 Saves`.
- Every backup is written, then read back and compared, before anything that depends on it happens (M18 if it fails).

## Give memory cards… on Installed Games

Builder check, call 6: the backup-first rule reaches Installed Games' Give memory cards… when the user chose to replace the cards already there (`MemoryCardRequest.ReplaceExisting`).

- Before a card is replaced, Loadout reads it. A card that holds any save is backed up whole first, as "OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2" in Whole cards, read back, and listed on this tab with " before Give memory cards… replaced it". An empty card isn't backed up.
- The Installed Games question adds: "The cards it replaces that hold saves are backed up to this PC first; PS2 Setup's Memory cards lists them." A backup that fails stops before anything is replaced (M18's words, "Nothing was replaced").
- It lands in the same commit as the card engine, which reads the card.

## In the Files tab

Project 4's Files tab shows the memory cards as files. By novice answers 5 and 6:

- **A card's save folders, its `OPL` folder and a launcher's folders** can only be copied to this PC in Files. Delete, Rename and Move are off there, with "Saves are deleted on the Memory cards tab, which keeps a backup you can restore." and a "Go to Memory cards" link. Both tabs use the one Core rule for a card's top folders, so they never disagree.
- **Anything that holds saves** (OPL's `VMC` folder, a `.bin` in it, a PCSX2 card) is always backed up before a delete there; Files never offers "Delete without a copy" for it.
- Every other file on a card works as Files designs it.

## Automatic backups (ask once per console)

**The question** (answer 2):

- Asked after the first Connect to a PS2 that Loadout hasn't asked before, once the page's read is on screen, on whatever page did the Connect. Its default is the safe yes (the novice review: leave it as it is).
- Only when that PS2 has at least one save on a memory card or on OPL's game cards. Never while Loadout Bay installs a game.
- Only with a Loadout Bay that reports the console's ID (B7, CONSOLE_INFO's new `console_id=`). Loadout keeps a SHA-256 of the ID, never the ID itself, and never logs either.
- Esc counts as "Don't back up". The answer is remembered for that PS2 either way, and Settings changes it.

**What it does:**

- It runs at a Connect **when Loadout Bay was started again since the last backup, or a card was put in or swapped** (B9, and my call). Loadout tells the first by CONSOLE_INFO's new `bay_started=`, and the second by CARD_INFO's swap sign and by a slot that held no card or another card last time. Saves change only when the PS2 played a game, which means leaving Loadout Bay, or when a card changes; so an F5 within the same run of Loadout Bay doesn't read the cards again.
- It covers both memory cards and OPL's game cards on the PS2's hard disk, locked parts included. It skips a save whose newest backup is the same. It only reads.
- **It gives way.** When anything else needs Loadout Bay (an install, a page's read, a write on this tab), it stops after the save it is copying, and goes on when Loadout Bay is free again in that session, otherwise at the next Connect. It never makes anything wait.
- **Progress**: the rail line "Backing up saves · 3 of 12", and PS2 Setup's status while it is the latest news. While PS2 Setup is shown, Cancel in the command bar stops it; the rest is copied at the next Connect.
- A save that fails is told in a Warn status and in the log. Nothing is ever modal.

**In Settings**, section "Backups", after "Conversions". The row names match project 4's "Files backups":

```
  Saves backups       C:\Users\<you>\Documents\PS2 Saves                      [Change…]
                      Where Loadout keeps backups of memory card saves: the newest 5 and the
                      first of each save, and whole cards until you delete them.
  Automatic backups   [x] Back up the PS2's saves at each Connect  (i)
                      For the PS2 at 192.168.77.2.
```

- **"Saves backups"**: the path, and "Change…" (AutomationProperties "Change the saves backups folder"). The folder dialog's title: "Choose where Loadout keeps saves". When backups exist, a question offers to move them, so Backups on this PC and Restore… keep working; Cancel keeps the old folder.
- **"Automatic backups"**: the CheckBox for the PS2 Loadout connected to last, named by its address in the note. Before Loadout has met one: "Loadout asks the first time it connects to a PS2.", and ticking it answers that question in advance. With several PS2s, each has its own answer.

## PCSX2

- Loadout reads `Documents\PCSX2\inis\PCSX2.ini` and lists every `.ps2` file and folder card in its card folder, with the slot each is in (B8). A portable PCSX2 isn't found.
- **While PCSX2 runs** (a process named `pcsx2-qt` or `pcsx2`), its cards are only read: writes are off with the reasons above, the picker's options say "PCSX2 is running", and Format… is off. Loadout checks again just before each write.
- A read while PCSX2 runs may catch a card mid-write. The engine's check then fails, the card shows "can't be read", and F5 reads it again.
- Sizes come with and without ECC; both are read.

## Long jobs, Cancel and closing Loadout

- **One job at a time per source.** While a write runs, the tab's other write actions and the other tabs' Save… are off (the page's IsIdle). Reading and selecting still work.
- **Cancel** stops at once. On a memory card, the save being written is removed again, and the saves before it stay done (when moving, they are deleted at the source). On a card image, nothing is written until the one write; Cancel before it changes nothing, and the one write can't be stopped. Tooltip: "Stops after removing the save being copied; the saves before it are done."
- **Leaving the page** doesn't stop a job. The rail line shows it and leads back.
- **Closing Loadout during a write** asks first (Appendix B). A format, and the one write of a card image, can't be stopped: a message says to wait. An automatic backup is stopped without asking.

## Keyboard, accessibility and look

- Ctrl+6 opens PS2 Setup; Ctrl+Tab and Ctrl+Shift+Tab switch tabs; F5 is Connect again.
- Card list: Up and Down; Left and Right fold a group; Shift+F10 or the Menu key opens a card's right-click menu. Save list: as above. Access keys are in every label.
- AutomationProperties: "Memory cards" (the card list), "Saves on memory card 1" (the save list), "Cover of KINGDOM HEARTS II", "Icon of KINGDOM HEARTS II", "Locked" for a lock; the group headings at HeadingLevel 2.
- A lock, cover or icon is never the only signal: line 2 and the tooltips say it in words.
- **Only existing tokens and styles**, plus two new geometries in `Shapes.xaml`: IconCard and IconLock. AppText; AppMuted (line 2, notes); AppLabel (headings, the plain card icon); AppWarn (Full, PCSX2 running, Corrupted Data, warning notes, a card-wide reason in the toolbar); AppDivider (an icon not yet read). The amber AppAccent only on a question's default button and on Connect before the first read. Type: Text.Label (headings), Text.Cell (rows), Text.Detail (line 2, the heading's line), Text.Body (SAVE DETAILS).
- **No chips.** The lock and line 2 carry the state.
- **Never shown**: `.bak`, `icon.sys`, `B?EXEC-SYSTEM` and other raw folder names as labels, Confirm/Never/Free, ECC. Folder names appear only in SAVE DETAILS, in tooltips and in "left out" items, where they help.

## Loadout Bay changes

Still protocol 8. New commands get new numbers; an older Loadout Bay answers them `-ENOSYS`, which gives the tab's M3 card ("Needs a newer Loadout Bay"). Each change is an executable change of Loadout Bay: host C tests and a new dev version. The ELF grows little: libmc is already linked (Task 7b). Answer 10 needs no Bay change: a VMC delete is a Confirm delete in OPL's partition that keeps no `.bak`.

**First, the shared Bay foundation task** (the coordinator's build order, before this project's own Bay changes): project 4's `%XX` name escapes and `PATH_TREE`, and Task 3's `partition_list_end` fix. So every name a card holds can be listed, backed up and deleted, and a card's folders can be counted.

1. **CARD_INFO** (new; B1). No arguments. For each slot: no card, a PS2 card, a PS2 card not formatted, a PlayStation card, or another kind; the free room in KB; the card's size when Loadout Bay can tell it; and whether a card was put in or swapped since this connection's setup was found. From mcGetInfo through `MCSERV`.
2. **A card swapped since the setup was found is refused** (my call; it closes a gap the guard has today). Loadout Bay keeps, per slot, the sign mcGetInfo gives when another card is put in (result -1, or a card where there was none). From then on until the connection ends, every command that would change that slot answers `-ESTALE`, as project 4's stick does. Loadout then reads again on a new connection. Without it, a FreeMcBoot card swapped in after the read would be judged by the setup of the card before it.
3. **CARD_FORMAT** (new). One slot, the flags word with the confirmed mark required. Loadout Bay lists the card's top folder again, then refuses (`-EACCES` with a reason) by the refusal rule above: any start-up file or folder, a launcher's settings file, ProtoPwn's file, a multi-install, `B?EXEC-DVDPLAYER`; a PS1 or other card; a top folder that can't be listed (unless MCMAN says the card isn't formatted); and a card swapped since the listing (mcGetInfo again, in the same command). `B?DATA-SYSTEM` alone doesn't refuse it. Then mcFormat, and the slot's setup is forgotten so the next command finds it again. The rule is a pure function over the listing (`guard.c`), so host tests cover it. Project 2's refuse rule (Loadout Bay reachable) is the PC's check, as on the other tabs.
4. **The guard's multi-install rule narrows** (answer 7, after the PCSX2 gate). Today `on_multi_install_card` makes every path on such a card Never. It becomes: on a multi-install card, Never for every `B?EXEC-*` and `B?DATA-SYSTEM` (as today), the whole of `SYS-CONF`, `BOOT` and `APPS`, files at the card's root, and OPL's settings files (`OPL/conf_*.cfg`, so project 2's O10 holds). Everything else is as on any card: Confirm, with "Loadout asks before it changes a memory card." A folder delete is judged by the strictest place inside it, as today, so the `OPL` folder can't be deleted there.
5. **A "new card file" flag for PATH_WRITE** (bit 1 of the flags word; B2, B3 and room). On a memory card, for a file that doesn't exist yet in a place Free by its place (not a launcher's file, not a settings file, not Never), the write goes straight to its name: no `.part`, no `.bak`, no copy at commit. So names of 27 to 31 bytes can be written, a file needs its own room only, and it is written once. PATH_COMMIT checks the size and the close's result (Task 7b's I1). A cut-short write, a failed chunk, Cancel and the end of the connection remove the file, as they remove a `.part` today. Refused with `-EEXIST` when the file exists, and `-EINVAL` on any other device or place. The confirmed mark is still needed, as for every card change. Names made this way keep the names Loadout Bay makes (no `%`).
6. **PATH_SETINFO** (new). On a memory card only: sets an entry's created and modified times, and its permission bits (read, write, execute, protected, hidden; never the kind bits), by mcSetFileInfo. Judged by the guard as a write of that path, so a Never place's dates can't be touched. Other devices answer `-ENOTSUP`.
7. **PATH_LIST on a card** also gives each entry's mode, in the upper half of the entry's flags word, which is zero today. The 80-byte entry doesn't change.
8. **CONSOLE_INFO** gains `console_id=` (B7: the drive controller's i.LINK ID by `sceCdRI`, else the network adapter's MAC) and `bay_started=` (B9: the PS2 clock's time when Loadout Bay started). setup_test's worst case still fits `SETUP_INFO_MAX`.

**SpeedTest**, so console tests need no TV steps: `<ip> card info`, `<ip> card format <1|2> --confirmed`, `<ip> path setinfo <path> …`, and `--new-card-file` for `path put`.

**Host C tests** (`make -C ps2 test`):

- The format rule: refused for each region's `B?EXEC-SYSTEM`, `B?EXEC-DVDPLAYER`, each launcher's settings file on a card, `SYS-CONF` drivers and `.dat` files, `PS2BBL`, each icon-exploit folder, ProtoPwn, a multi-install, a PS1 card, a top folder that can't be listed, a swapped card; allowed for a card with saves and `B?DATA-SYSTEM` only, an empty card, and an unformatted one.
- The multi-install rule: an ordinary save folder's write, mkdir and delete are Confirm; each of FreeMcBoot's folders, a root file and `OPL/conf_opl.cfg` are Never; a delete of the `OPL` folder is Never; the same paths on a card without the `.dat` keep today's classes.
- The new card file flag: allowed for a new file in a save folder; refused for an existing file, a launcher's file, a settings file, a Never place, the hard disk and the stick; a 31-byte name accepted, 32 refused; the partial file removed after a failed chunk and at close.
- PATH_SETINFO: Never places refused, a save's file Confirm, kind bits refused, other devices `-ENOTSUP`.
- The swap sign: the mapping of mcGetInfo's results, and refusal until the connection ends.
- CONSOLE_INFO's new keys within the worst case.

## Build and plan order

- The four designs (projects 2 to 5) are approved as a set. Plans are written one project at a time, each after the previous project has landed, so names and command numbers come from real code: project 2, then Task 2c (a Bay coverage fix and the 128 GiB fence), then this project, then 4, then 5.
- **This project's plan starts with the shared Bay foundation task** (above). Then, in this order: the Bay's card changes (1 to 8) with their host tests; the engine, the save formats and the icons in Core, with Give memory cards…'s backup-first in the same commit as the engine; the tab; the multi-install gate last, as its own step that can be held back.

## Testing

**Fixtures** (builder check: no real games' saves in the public repo, as their icons are the publishers' art):

- **Committed, synthetic**: saves the tests make themselves, with Loadout's own icon and titles such as "Loadout test 27", in cards of each kind (PCSX2 `.ps2` of 8 MB with ECC, OPL `.bin` of 8 and 64 MB written by `VmcImage`, a folder card), damaged images made from them (cut short, a chain that loops, a cluster in two chains, a bad superblock), and the same saves as `.psu`, `.max`, `.cbs`, `.sps` and `.xps` made by a converter, each with a SOURCE note.
- **Local only, skipped when missing**: cards holding real games' saves, made by playing games from the owner's game folder in PCSX2, an OPL card written by OPL itself, a card FreeMcBoot's installer made in multi-install mode, and saves from save sites. The tests that use them say they were skipped.

**.NET, Core**, with tests that fail first:

- **The engine**: every fixture reads, with names, sizes, modes and times as PCSX2's browser shows them; listing from the superblock, FAT and folder clusters alone gives the same as a whole read; a damaged card is only read; write, delete and format round-trip, and every untouched entry stays byte for byte; ECC matches what PCSX2 writes; a multi-install's shared clusters are never freed; shared clusters elsewhere make a card read-only; sizes of 8 to 64 MB; free room and a save's size as the PS2 counts them.
- **Save files**: each format reads to the same files as the `.psu` of the same save; `.psu` written by Loadout reads back the same and opens in wLaunchELF; bad files (a long name, a path out of its folder, wrong sizes) refused.
- **Titles and icons**: Shift-JIS titles with their line break, NFKC; the disc ID from folder names; icons drawn as stills compared with saved pictures within a tolerance, a compressed texture among them.
- **Rules**: the never-write list on every card type; launcher folders and the `OPL` folder; the Format refusal (answer 6: `B?DATA-SYSTEM` alone allowed; `B?EXEC-DVDPLAYER` refused); the multi-install rule; Loadout Bay's refuse rule for Format; "left out" items; room, with folder entries and Loadout Bay's extra cluster; the newest 5 and the first per save per card, whole-card backups never trimmed but a job's own, "the same" by contents; backup names; Restore's default; the Picker's default; the delete box's disabled cases; the one top-folder rule the Files tab shares.
- **Against FakeLoadoutBay** (with the new commands): the write order (folder, files, `icon.sys` last, times); the read-back before a move's delete; a replace deleting before writing; answer 10's steps, and a cut after each one (before the delete, after it, during the write, before the read-back) with what the next Connect does for each; a real card's cut write and cut delete giving the next Connect's questions, Keep never deleting; the swap status; guard refusals (M16); a full card mid-way (M15); a card taken out (M14); a backup that fails (M18); Cancel; Give memory cards…'s backup before a replace; and the automatic backup's rules (when it runs, giving way).
- **The App**: the tab's states and texts (Appendix A and B), the frame change (tabs visible while not connected), the right-click menu and its disabled reasons, and ReadmeTests for the README's new labels.

**PCSX2, the GUI**, with unique save names so one round settles each check (screenshots go to an independent UX agent):

- Read PCSX2's own cards with PCSX2 closed, and open the tab while it runs (writes off).
- Copy a save from PCSX2's card to a game's OPL card on PCSX2's hard disk, then start the game in OPL with that card and load the save.
- Add a `.max` from a file to memory card 2 through Loadout Bay, see it in the PS2's browser in PCSX2, and load it in its game.
- Copy to… with "Delete them here once copied" from memory card 1 to memory card 2; Delete…; Restore…; see each in the browser.
- Back up a whole card and open the `.ps2` as a card in PCSX2.
- Format memory card 2 through Loadout Bay and see it empty in the browser; see Format disabled on a card with FreeMcBoot; format an OPL game card and a PCSX2 card.
- Cut writes: close PCSX2 in the middle of a write to an OPL game card on its hard disk, start it again, Connect, and see the card put back; the same in the middle of a save written to memory card 2, and see the question.
- **The multi-install gate**: make a card in multi-install mode with FreeMcBoot's own installer in PCSX2 (from its official release, with a SOURCE note in `Documents\PS2-Homebrew-Tools`). Through Loadout Bay: add a save, copy one off, delete one. Then start FreeMcBoot from that card in PCSX2, and check with the engine that every shared entry still points where it did and the card passes its check. Only then is the guard change kept.
- The ask-once question, an automatic backup, and its giving way to an install.
- A drive card changed in place on an X: or Y: test drive, then OPL in PCSX2 loading the save from it (with the drive image attached).

**The owner's console only with the owner's OK.** First a read-only round: Connect, see the cards and OPL's game cards, Back up, Back up the whole card, the ask-once question and an automatic backup. **The first real memory card write waits until the owner is at the console, on Tuesday 2026-12-01 or later**: one Copy to… of a synthetic save to memory card 2, seen in the browser, then deleted. Format on the console only on a spare card, with the owner's explicit OK; never on the card FreeMcBoot starts from (Loadout Bay refuses it anyway).

## README and CHANGELOG

- **README**: a new paragraph, "Saves and memory cards", after project 2's "Set up the PS2": what the tab lists (the PS2's memory cards, OPL's game cards on its hard disk and on a USB stick or SD card, PCSX2's cards); Back up, Copy to… (and moving), Restore…, Delete…, Add from a file… with the five formats; that a backup is kept on this PC before anything is deleted, replaced or formatted, in `Documents\PS2 Saves`; whole-card backups PCSX2 opens; Format…, and that it is never done on a card that starts the PS2; that start-up files are copied but never changed; automatic backups, asked once per PS2, the newest 5 and the first of each save; and that Give memory cards… backs up a card holding saves before it replaces it.
- **THIRD-PARTY-NOTICES.txt**: any code ported for the save formats or the icons, with its licence (Left to the builder).
- **CHANGELOG**: the 0.12.0 entry.
- ReadmeTests guard the new labels. Version `0.12.0-dev.N` per executable change.

## Left to the builder

- Names and places in code: the engine, the save formats, `icon.sys` and the icon renderer in Core; the tab's view model; the SQLite tables for backups, job records and each console's answer.
- **Check first in PCSX2 that mcFormat and mcSetFileInfo work with `rom0:MCSERV`** (Task 7b found mcRename doesn't). If mcFormat doesn't, stop and ask the owner: another card driver is a bigger change. If mcSetFileInfo doesn't, copies on a real card carry the PS2's time of the copy; "Saved" then shows that time for them, and "saved later" compares contents only.
- **Check whether OPL writes a card's sectors directly**, so its file date doesn't change when a game saves. If dates do change, the cache of OPL's game cards goes by size and time alone.
- The characters real save names use: survey the local fixtures and saves from save sites. If names with characters outside those Loadout Bay makes are common, the new card file flag (and PATH_MKDIR on a card) may take `%XX` names within project 4's card rules (no `? * : " < > | \`, no byte below 0x20), with host tests; otherwise keep the "left out" item.
- ECC as PCSX2 computes it; MCMAN's order for taking free clusters; how a folder's entries count toward a save's size; the PS2 browser's figure for a save's size and a card's free room, checked against the browser in PCSX2.
- A real card's size for "of 8,000 KB": from CARD_INFO if Loadout Bay can tell it, else left out.
- MCMAN's backup blocks: an image whose backup block says a write was cut short is only read, or put right as MCMAN would.
- PCSX2's folder card layout (`_pcsx2_superblock`, `_pcsx2_index`), and its format.
- The icon's camera and lights for the still, so it looks as the PS2's browser shows it; the icon cache's place in Loadout's data folder.
- How the automatic backup gives way, and where the next Connect's put-right runs: one owner of the Loadout Bay connection in the App.
- How a job record matches a real card's save at the next Connect (slot, folder listing), and when a record for a card never seen again is dropped.
- Which console ID: `sceCdRI` on every model, else the MAC.
- The QuestionDialog's CheckBox (Copy to…'s delete box) with a reason line under it, and a context menu item with a muted second line.
- Command numbers, payload layouts and status codes; the new SpeedTest commands' output.
- Real card speed (Task 10's open item): time a card read and write, and adjust the busy texts if a job takes long.
- FreeMcBoot's installer for the PCSX2 gate, the converter for the save fixtures, and the local fixtures' folder, with SOURCE notes.
- THIRD-PARTY-NOTICES.txt for any ported code (such as LZARI) and its licence.
- Texts for cases the advice didn't word, in Loadout's tone, for the UX agent's review.
- Log lines for reads and writes (never the console ID).

## Calls I made

Each one line, for the owner to check:

1. Approach: one card engine in Core for every card image, Loadout Bay's card commands for real cards (not a card driver on the PS2, not an outside tool).
2. The engine reads any size from 8 to 64 MB, with or without ECC, as Loadout's own OPL cards come in those sizes.
3. OPL's game card on the hard disk is read back after its write (answer 10's flow); a mismatch puts the PC backup back at once.
4. No save on a real card is written over: a replace backs up the old one to this PC, deletes it, then writes the new one, so the card keeps no `.bak` in a save.
5. A new "new card file" flag lets Loadout Bay write new save files straight to their names (no `.part`), which allows 27-to-31-byte names and halves the room and time.
6. New PATH_SETINFO, and modes in PATH_LIST on cards, so copies keep their dates and modes; the created time is taken as the modified time.
7. New CARD_INFO for each slot's kind and free room.
8. A card swapped since the read is refused by Loadout Bay (`-ESTALE`) until the next connection (a guard gap closed).
9. CONSOLE_INFO gains `console_id=` (i.LINK ID, else MAC; Loadout keeps only its SHA-256) and `bay_started=`.
10. The automatic backup also runs after a card was put in or swapped, not only after Loadout Bay was started again.
11. `B?EXEC-DVDPLAYER` (the DVD player update) refuses Format too, as the PS2 starts it from the card.
12. A card whose top folder can't be listed isn't formatted; an unformatted one can be.
13. Format checks project 2's refuse rule (the last way to start Loadout Bay).
14. The `OPL` folder and folders a launcher starts from, on the PS2's memory cards, can be backed up and copied but not deleted or moved here (the adviser allowed it with a question item).
15. A save that would land on a launcher's file, or an `OPL` folder going to a PS2 memory card, is left out.
16. On a multi-install card, FreeMcBoot's folders are every `B?EXEC-*`, `B?DATA-SYSTEM`, `SYS-CONF`, `BOOT` and `APPS`, whole, plus root files and OPL's settings files.
17. A card image with shared clusters outside FreeMcBoot's folders is only read.
18. Drive cards are written in place, changed pages only, with a whole-card backup kept until the write reads back.
19. PCSX2 `.ps2` cards are written as a new file and swapped in.
20. "The same save" means the same folder name and contents; times and modes don't count.
21. A real card's whole-card backup is rebuilt from its files, and grows to 16 MB or more when a multi-install's shared files don't fit 8 MB.
22. Every write is read back and compared, also a plain Copy to…, not only a move.
23. Only `.psu` (saves) and `.ps2` (whole cards) are written; the other four formats are read only, as nothing on the tab writes them.
24. Backups' sources are kept by console ID and slot or card name, so Restore… finds the card on the right PS2.
25. The frame change: PS2 Setup's tabs stay visible while not connected, the PS2-only tabs show the not-connected card inside.
26. The multi-install texts once its saves can be changed: no "only read" in the list, and the heading line "FreeMcBoot starts the PS2 from this card, set up for several PS2 models"; the adviser's read-only texts stay as the fallback if the PCSX2 gate fails.
27. Format's question names "Your System Configuration" as erased, and that the PS2 makes it again.
28. New SpeedTest commands for cards, so console tests need no TV steps.
29. Move to… is merged into Copy to… as the CheckBox "Delete them here once copied (a backup stays on this PC)", off each time (the novice review's clutter fix; moving is still one dialog).
30. Format… moves from the card's heading to its right-click menu, and stays on the not-formatted card's empty state (the novice review's clutter fix; still offered).
31. Renames from the novice review and novice answer 9: "Backups on this PC", "Delete backups…", "Show the backups", "Delete this backup…", "LOCKED", "OPL'S GAME CARDS", and "Restore…" for "Put back…".
32. Restore… is in the toolbar for one selected save, as well as in SAVE DETAILS.
33. Every write to a memory card says "Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; a write to OPL's game card on the hard disk says "Leave the PS2 on until Loadout says it's done."
34. Refusals show at the control: the toolbar's middle says why a button is off, and a disabled Format… shows its reason under it.
35. After a cut write to OPL's game card on the hard disk, the next Connect puts the backup back without a question (answer 10), but only when the card on the PS2 is missing or neither the old nor the new image.
36. A drive card's cut in-place write is put right the same way when the drive is plugged in again.
37. A real card's cut write asks at the next Connect: "Delete it" or "Keep it", Keep the default, "Delete it and restore the one before" for a replace; a cut delete asks "Restore it" (default) or "Finish deleting it".
38. Copy to… is Kind Warn with Cancel the default when it replaces a save or the delete box is ticked, as Add is.
39. The first backup of each save is never trimmed (novice answer 8); a new backup deletes the oldest beyond the newest 5 and the first.
40. Whole-card backups Loadout makes on its own (before a format, before Give memory cards… replaces a card, a change that didn't finish) are listed and kept until deleted; the one a job makes only for itself is deleted when the job is done.
41. Give memory cards… backs up a card that holds saves, whole, before it replaces it; an empty card isn't backed up (builder check, call 6).
42. The Files tab uses this tab's Core rule for a card's top folders: saves, the `OPL` folder and a launcher's folders are copy-to-PC only there (novice answers 5 and 6; project 4 builds it).
43. Committed fixtures are synthetic; real games' saves and FreeMcBoot's card are local-only tests, skipped when missing (builder check, call 5).
44. OPL's game cards are listed from their superblock, FAT and folder clusters read at offsets, with a cache, and read whole only to back up or change them (builder check, call 3).
45. Delete backups… and Delete this backup… say when they are the only copies, and their button is "Delete for good".
46. The Settings rows are "Saves backups" and "Automatic backups", to match project 4's "Files backups".
47. SAVE DETAILS gets "Show in Files" for a save on a real card once Files is built, and a save's row on a card image lists its files in its tooltip (the novice review's power-user list).
48. A save Loadout Bay can't name is still left out on write, but can be listed, backed up and deleted through the shared foundation's `%XX` names.
49. This tab never shows the frame's unsaved-edits dot, and leaving the page during a card job doesn't ask.

## Open for the owner

Nothing from this round. Every novice-review item for this tab was a wording, clutter or consistency fix and is applied (calls 29 to 49). The bigger ones were settled by the owner's answers: Files' card rules (novice answer 5), saves always backed up before a delete (6), the newest 5 and the first (8), Restore (9), and replacing OPL's game cards (answer 10).

## Appendix A: the tab's states

The page's states (P1 to P11) are the frame's. Each status is a headline / detail pair.

| # | State | Card list (detail) | Right column | Toolbar and links | Status |
|---|---|---|---|---|---|
| M1 | Not connected, nothing on this PC | "The PS2" · "Not connected" | EmptyState: "Connect to see the PS2's memory cards" / "Start Loadout Bay on the PS2, then Connect. OPL's game cards on a USB stick or SD card, and PCSX2's cards, show here without it." [Connect] [Find Bay] (P1: "Set the PS2's address in Settings, or Find Bay.") | hidden | P1/P2 |
| M2 | Not connected, cards on this PC | as M1, plus their groups | the first PC card selected | as for that card | P1/P2 |
| M3 | Loadout Bay too old | "The PS2" · "Needs a newer Loadout Bay" | EmptyState: "Update Loadout Bay to see the PS2's memory cards" / "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its cards." [Update Loadout Bay] | hidden | P7 |
| M4 | Reading a card | "Reading…" + spinner | rows appear as they are read; icons fill in later | off until the card is read | P3, or Busy "Reading memory card 1" / "12 of 18 saves" |
| M5 | No card in a slot | "No card" | EmptyState: "No memory card in slot 2" / "Put one in and choose Connect again." With OPL's MX4SIO setting on, it adds: " An SD card adapter (MX4SIO) there isn't a memory card." | hidden | — |
| M6 | A PlayStation card | "A PlayStation card" | EmptyState: "A PlayStation memory card is in slot 2" / "Loadout reads PS2 memory cards only." | hidden | — |
| M7 | Not formatted | "Not formatted" | EmptyState: "Memory card 2 isn't formatted" / "Format it to keep PS2 saves on it." [Format…] | — | — |
| M8 | Can't be read | "Can't be read" | EmptyState: "Loadout can't read memory card 2" / "<message>. Take it out, put it back and choose Connect again." | — | — |
| M9 | A card image Loadout can't read | "SLUS_210.05_0 · can't be read" | EmptyState: "Loadout can't read this card" / "SLUS_210.05_0.bin isn't a memory card Loadout knows, so it changes nothing in it." [Back up the whole card] | Back up the whole card | — |
| M10 | Card full | "Full", in AppWarn | list as usual | Copy to…'s notes say it | — |
| M11 | Multi-install | "3,412 KB free" (before the gate: "… · only read") | the heading line above | FreeMcBoot's folders locked; Format… off. Before the gate: Delete, Restore, Add, Format and the delete box off, with the reason in the toolbar's middle; Back up and Copy to… on | — |
| M12 | PCSX2 running | "… · PCSX2 is running" | heading line in AppWarn | writes off, the reason in the toolbar's middle; picker options say so | — |
| M13 | Card changed since the read (or Loadout Bay's swap status) | — | read again | — | Warn "Memory card 1 changed since Loadout read it" / "Loadout read it again and changed nothing. Check the saves and try again." |
| M14 | Card taken out during a write | "No card" | M5 | — | Error "Memory card 2 isn't in the PS2" / "2 of 5 saves were copied before it was taken out: KINGDOM HEARTS II and FINAL FANTASY X. Put it back and choose Connect again; Loadout then checks the save it was copying." (none: "Nothing changed on it. Put it back and choose Connect again.") |
| M15 | No room mid-way | — | — | — | Error "There isn't room on memory card 2" / "SILENT HILL 2 needs 1,203 KB, and 380 KB is free. It wasn't copied; the 2 saves before it were." |
| M16 | The guard refused | — | — | — | Error "Loadout Bay keeps this as it is" / "<reason>. Nothing changed." |
| M17 | Connection lost during a write | — | — | — | Error "Some saves may not be copied" / "The connection was lost while Loadout Bay was writing FINAL FANTASY X to memory card 2. Connect again: Loadout checks what the card has. The saves are still on memory card 1." (moving: "…on memory card 1 or on this PC"; a delete: "Backups on this PC has every save it was deleting."; OPL's game card: "The connection was lost while Loadout Bay was writing OPL's card for Kingdom Hearts II. Connect again: Loadout puts its backup back if the card isn't whole.") |
| M18 | The backup on this PC failed (before a delete, move, replace or format) | — | — | — | Error "Nothing was deleted" (or "Nothing was moved", "Nothing was replaced", "Memory card 2 wasn't formatted") / "Loadout couldn't back up KINGDOM HEARTS II to this PC first: <message>. Check the saves backups folder in Settings." |
| M19 | Drive taken out | its group goes | the next card | — | Error "USBSTICK (X:) was taken out" / "2 of 5 saves were copied before that. Plug it in again to see its cards." During an in-place write: "Loadout was writing OPL's card for Kingdom Hearts II. Plug the drive in again, and Loadout puts the card back as it was." |
| M20 | Saves backups folder can't be opened | "Backups on this PC" · "Can't be read" | EmptyState: "Loadout can't open the saves backups folder" / "<message>. Choose another in Settings." [Settings] | Back up and every backup-first action off: "Loadout can't keep backups on this PC: choose a saves folder in Settings." | — |
| M21 | Loadout Bay busy (installing, Installed Games reading) | — | — | writes off | P8 / P9 |
| M22 | A card job running | the target's detail updates as it goes | — | writes off; Cancel in the command bar | Busy lines in Appendix B |
| M23 | No backups on this PC yet | "Backups on this PC" · "None yet" | the empty text above | — | — |
| M24 | A card image whose check failed | "… · only read" | the list as read, a muted line under the heading: "Loadout only reads this card: its files don't add up, so changing it could lose saves." | writes and Format off | — |
| M25 | A write cut short, found at the next Connect | as read | — | — | OPL's game card or a drive card: the Warn in Appendix B ("… is back as it was"); a memory card: the question in Appendix B |

## Appendix B: questions, dialogs and news

All are QuestionDialog unless said. Texts are verbatim; figures are examples the builder fills in.

### Back up (no question)

- Busy: "Backing up 2 saves" / "From memory card 1 to Documents\PS2 Saves."
- Ok: "2 saves backed up" / "In Documents\PS2 Saves. Backups on this PC lists them."
- Nothing changed: Ok "Already backed up" / "KINGDOM HEARTS II hasn't changed since its backup of 27 Nov 2026, 14:05." (several: "They haven't changed since their last backups.")

### Back up the whole card (no question)

- Busy: "Backing up memory card 1 · 4 of 12" / "To Documents\PS2 Saves\Whole cards."
- Ok: "Memory card 1 is backed up" / "As "Memory card 1 · 2026-11-27 14.05.ps2", under ON THIS PC. PCSX2 can use it as a memory card too."

### Copy to…

```
┌ Copy 2 saves to another card ────────────────────────────────────────┐
│ They stay on memory card 1 as well.                                   │
│ To  [Kingdom Hearts II · OPL's card on the PS2 · 7,910 KB free    ▾]  │
│   KINGDOM HEARTS II · 184 KB                                          │
│   FINAL FANTASY X · 412 KB · replaces the one there, saved 12 Oct 2026│
│ [ ] Delete them here once copied (a backup stays on this PC)          │
│ They need 596 KB, and OPL's card for Kingdom Hearts II has 7,910 KB   │
│ free. Leave the PS2 on until Loadout says it's done. The saves they   │
│ replace are backed up to this PC first.                               │
│                                                    [Copy]  [Cancel]   │
└───────────────────────────────────────────────────────────────────────┘
```

- Kind Question with Copy the default; Kind Warn with Cancel the default when something is replaced or the box is ticked. The note is in AppWarn when it warns.
- Title: "Copy 2 saves to another card" / "Copy KINGDOM HEARTS II to another card".
- Body: "They stay on memory card 1 as well." With the box ticked: "Loadout copies them, checks the copies, keeps a backup of each on this PC, and then deletes them from memory card 1." A memory card as the source, box ticked, adds: " Leave memory card 1 in the PS2, and the PS2 on, until Loadout says it's done." From Backups on this PC: "Loadout copies the newest backup of each."
- CheckBox: "Delete them here once copied (a backup stays on this PC)". Disabled, with its reason under it, muted: "Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models." / "Close PCSX2 first: it keeps its memory cards open while it runs." / "OPL keeps its settings in this folder. The OPL's settings tab changes them." / "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first."
- Picker "To": "Memory card 2 · 6,100 KB free"; "Kingdom Hearts II · OPL's card on the PS2 · 7,910 KB free"; "Kingdom Hearts II · OPL's card on USBSTICK (X:) · 8,000 KB free"; "Mcd001 · PCSX2's card in slot 1 · 7,422 KB free"; a card that can't take them: "Memory card 1 · only read", "Mcd001 · PCSX2 is running".
- Items: "KINGDOM HEARTS II · 184 KB"; "FINAL FANTASY X · 412 KB · replaces the one there, saved 12 Oct 2026"; "SILENT HILL 2 · already there, the same"; "OPENTUNA · left out: Loadout never puts files that start the PS2 on a card"; "BOOT · left out: FreeMcBoot's menu starts BOOT.ELF from this folder on memory card 1"; "OPL · left out: OPL's settings on the PS2's memory cards are set on the OPL's settings tab"; "<name> · left out: Loadout Bay can't write a save named BASLUS-21005KINGDOM#2".
- Note, its sentences in this order:
  - Fits: "They need 596 KB, and memory card 2 has 6,100 KB free."
  - A memory card as the target: "Leave memory card 2 in the PS2, and the PS2 on, until Loadout says it's done." OPL's game card on the PS2: "Leave the PS2 on until Loadout says it's done."
  - Something is replaced (warning): "The saves they replace are backed up to this PC first."
  - The one there was saved later (warning): "The FINAL FANTASY X on memory card 2 was saved later than this one."
  - Doesn't fit (warning, Copy off): "They need 596 KB, and memory card 2 has 380 KB free. Delete saves you don't need there, or choose another card."
  - Read-only target (Copy off): "Loadout only reads memory card 1: it holds a FreeMcBoot multi-install, for several PS2 models." (before the gate), or "Loadout only reads this card: its files don't add up, so changing it could lose saves."
  - PCSX2 running (Copy off): "Close PCSX2 first: it keeps its memory cards open while it runs."
  - Nothing to do (Copy off): "They're all on memory card 2 already, the same."
  - One installed game with no OPL card yet: "Kingdom Hearts II has no OPL card yet: Give memory cards… on Installed Games makes one."
- Buttons: "_Copy" / "Cancel"; with the box ticked, "_Copy and delete here" / "Cancel".
- News:
  - Busy: "Copying to memory card 2 · 2 of 5" / "FINAL FANTASY X. Leave memory card 2 in the PS2, and the PS2 on, until Loadout says it's done." (the second sentence only for a memory card). With the box ticked: "Moving to memory card 2 · 2 of 5". A card image, at its one write: "Writing OPL's card for Kingdom Hearts II" / "On the PS2's hard disk. Leave the PS2 on until Loadout says it's done." (a drive: "On USBSTICK (X:).")
  - Ok: "2 saves copied to memory card 2" / "They're on memory card 1 as well."
  - Ok, box ticked: "2 saves moved to memory card 2" / "They were deleted from memory card 1 once their copies were checked. A backup of each is on this PC."
  - Skipped ones add: " 1 was there already, the same."
  - Cancelled: Warn "Copying stopped" / "2 of 5 saves were copied: KINGDOM HEARTS II and FINAL FANTASY X."

### Add from a file…

- File dialog title: "Add saves to memory card 1". Filter: "PS2 saves (*.psu, *.max, *.cbs, *.sps, *.xps)|*.psu;*.max;*.cbs;*.sps;*.xps|All files (*.*)|*.*". Several files may be picked.
- Question: title "Add 2 saves to memory card 1?"; body "They go on the card as the PS2's browser shows saves." A memory card adds " Leave memory card 1 in the PS2, and the PS2 on, until Loadout says it's done." (OPL's game card on the PS2: " Leave the PS2 on until Loadout says it's done.") A replace adds " The saves they replace are backed up to this PC first."
- Items: "SILENT HILL 2 · 1,203 KB · from Silent Hill 2.max"; "· replaces the one there, saved 12 Oct 2026"; "· already there, the same"; "X.max · left out: it isn't a PS2 save Loadout can read"; "OPENTUNA.psu · left out: Loadout never puts files that start the PS2 on a card"; and the other "left out" items above.
- Buttons: "_Add" / "Cancel". With a replace: Kind Warn, CancelIsDefault, "_Add and replace".
- They don't fit (checked first; Kind Warn message, OK only): title "There isn't room on memory card 1"; body "These saves need 1,387 KB, and memory card 1 has 380 KB free. Delete saves you don't need, or add them to another card."
- None can be read (Kind Error, OK only): title "Loadout can't read these files"; body "Silent Hill 2.max isn't a PS2 save Loadout can read, or it's damaged. Loadout reads .psu, .max, .cbs, .sps and .xps saves."
- News: Busy "Adding to memory card 1 · 1 of 2"; Ok "2 saves added to memory card 1" / "You'll see them in the PS2's memory card browser." (an OPL game card: "OPL gives them to the game with its card.")

### Delete…

- Title: "Delete 2 saves from memory card 1?" / "Delete KINGDOM HEARTS II from memory card 1?"
- Body: "Loadout backs them up to this PC first, then deletes them from the card. Backups on this PC and Restore… bring them back." A memory card adds " Leave memory card 1 in the PS2, and the PS2 on, until Loadout says it's done." (OPL's game card on the PS2: " Leave the PS2 on until Loadout says it's done.")
- Items: "KINGDOM HEARTS II · 184 KB", and so on.
- Kind Warn, CancelIsDefault. Buttons: "_Delete" / "Cancel".
- A save that can't be read (Kind Warn, Destructive): title "Delete KINGDOM HEARTS II for good?"; body "Loadout can't read it, so it can't keep a backup on this PC first. Deleting it frees 184 KB."; buttons "_Delete for good" / "Cancel".
- News: Busy "Deleting from memory card 1 · 1 of 2" / "Each is backed up to this PC first."; Ok "2 saves deleted from memory card 1" / "3,812 KB free now. Backups on this PC has them."

### Restore…

- From a save on a card: title "Restore an earlier KINGDOM HEARTS II?"; body "The save on memory card 1 is replaced with the backup you choose. The one there now is backed up to this PC first. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."
- From Backups on this PC, a save no longer on its card: title "Restore KINGDOM HEARTS II?"; body "It goes back to memory card 1, where Loadout backed it up from."
- Picker "Backup", newest first, the first last: "Saved 27 Nov 2026, 14:05 · 184 KB · as on the card"; "Saved 20 Nov 2026, 21:30 · 180 KB"; "Saved 2 Mar 2025, 10:12 · 170 KB · the first backup".
- Notes: "Backed up from memory card 1."; the backup that matches the card (Restore off): "This backup is the same as the save on the card."; the card holds a different one now (warning): "It replaces the one there now, which is backed up to this PC first."; the card isn't here (Restore off): "Memory card 1 isn't here: connect to the PS2, or use Copy to… for another card."
- Kind Warn, CancelIsDefault. Buttons: "_Restore" / "Cancel".
- News: Ok "KINGDOM HEARTS II is restored as saved 20 Nov 2026, 21:30" / "On memory card 1. The one it replaced is in Backups on this PC."

### Format…

- **Refusal reasons** (the right-click menu's Format… disabled; the reason as its muted second line and its tooltip):
  - "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete…." The same with OpenTuna, FunTuna, FortuNa, PS2BBL or OSDMenu in place of FreeMcBoot (a multi-install says FreeMcBoot), or "…and its start-up files are on this one." when no name is known.
  - "Loadout never formats a card the PS2 starts a program from, and the PS2's DVD player update is on this one. To clear its saves, select them and choose Delete…."
  - "Loadout Bay could no longer be started: FreeMcBoot's menu starts it from this card." / "Loadout Bay could no longer be started: OPL reads its settings from this card."
  - "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2."
  - PCSX2 running: "Close PCSX2 first: it keeps its memory cards open while it runs."
- **A memory card with saves** (Kind Warn, Destructive; Cancel the default, no amber button): title "Format memory card 2?"; body "Formatting erases everything on memory card 2: 9 saves, 2,140 KB. Loadout first backs up the whole card to this PC, and formats it only once that backup is complete; you can copy saves back from it. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; items: the first 8 saves "KINGDOM HEARTS II · 184 KB", then "and 3 more"; with it, "Your System Configuration · 5 KB · the PS2 makes it again when it plays a game", and the items for folders other tabs own ("FreeMcBoot's menu item "wLaunchELF" won't start any more.", "OPL then reads its settings from the hard disk, or uses its own."); buttons "_Back up and format" / "Cancel".
- **A formatted card with no saves**: body "Memory card 2 has no saves. Formatting makes it a fresh, empty PS2 memory card. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; button "_Format".
- **A card that isn't formatted**: body "Memory card 2 isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; button "_Format".
- **Some saves can't be read during the backup** (nothing is formatted yet; Kind Warn, Destructive): title "Some saves on memory card 2 can't be read"; body "Loadout backed up 7 of 9 saves to this PC. These 2 can't be read, so formatting loses them. If the card is damaged, formatting may be the only way to use it again."; items: the 2 saves; buttons "_Format anyway" / "Cancel". Cancel gives Warn "Memory card 2 wasn't formatted" / "The 7 saves Loadout could read are in its backup under ON THIS PC."
- **An OPL game card or a PCSX2 card**: title "Format OPL's card for Kingdom Hearts II?" / "Format PCSX2's Mcd001?"; body "Formatting erases everything on SLUS_210.05_0, on the PS2's hard disk: 3 saves, 412 KB. Loadout first backs up the whole card to this PC. The card keeps its name and size, so OPL goes on using it. Leave the PS2 on until Loadout says it's done." (a drive: "…on USBSTICK (X:)…", without the last sentence; PCSX2: "…so PCSX2 goes on using it.", without it); buttons "_Back up and format" / "Cancel".
- **News**: Busy "Backing up memory card 2 · 3 of 9", then "Formatting memory card 2" / "Leave the card in the PS2, and the PS2 on, until Loadout says it's done." (no Cancel); Ok "Memory card 2 is formatted" / "It's empty now. Its backup is under ON THIS PC: open it, and Copy to… puts saves back."

### Backups on this PC and whole-card backups

- **Delete backups…** (Kind Warn, Destructive): title "Delete the backups of 2 saves?"; body "Their 7 backups on this PC are deleted for good." then one of: " The saves on their cards stay as they are." / " KINGDOM HEARTS II isn't on its card any more: these are its only copies." (several: " 2 of them aren't on their cards any more: these are their only copies."); buttons "_Delete for good" / "Cancel".
- **Delete this backup…** (Kind Warn, Destructive): title "Delete this backup of memory card 1?"; body ""Memory card 1 · 2026-11-27 14.05.ps2" is deleted from this PC for good. The card stays as it is." Made before a format: ""Memory card 2 · 2026-11-27 14.05.ps2" is deleted from this PC for good. It is the only copy of what memory card 2 held before it was formatted." Kept after a change that didn't finish: "…It is the copy of OPL's card for Kingdom Hearts II from before a change that didn't finish."; buttons "_Delete for good" / "Cancel".

### After a write that was cut short (at the next Connect)

- **OPL's game card on the PS2** (no question; Warn status): "OPL's card for Kingdom Hearts II is back as it was" / "The PS2 went off or the connection was lost while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again." If it can't be put back: Error "OPL's card for Kingdom Hearts II isn't whole" / "Loadout couldn't put its backup back: <message>. The backup is under ON THIS PC; Connect again to try once more."
- **A drive card**, when the drive is plugged in again (Warn status): "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was" / "The drive was taken out while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again."
- **A save half-written on a memory card** (Kind Warn; Keep the default): title "A save on memory card 2 may not be whole"; body "The PS2 went off or the connection was lost while Loadout was copying KINGDOM HEARTS II to memory card 2, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser." When it was replacing a save, the body adds: " The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02."; buttons "_Delete it" (replacing: "_Delete it and restore the one before") / "_Keep it". Done: Ok "The incomplete KINGDOM HEARTS II is deleted from memory card 2" (or "…and the one before is restored").
- **A save half-deleted on a memory card** (Kind Warn; Restore the default): title "A save on memory card 1 was only partly deleted"; body "The PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole."; buttons "_Restore it" / "_Finish deleting it".
- **A format cut short** (Warn status): "Memory card 2 may not be formatted whole" / "The PS2 went off while it was formatted. Its backup is under ON THIS PC: format the card again, then Copy to… puts saves back."

### Give memory cards… on Installed Games

- The question's added line: "The cards it replaces that hold saves are backed up to this PC first; PS2 Setup's Memory cards lists them."
- Busy: "Backing up OPL's card for Kingdom Hearts II" / "Before Give memory cards… replaces it."
- A backup that fails: Error "Nothing was replaced" / "Loadout couldn't back up OPL's card for Kingdom Hearts II to this PC first: <message>. Check the saves backups folder in Settings."

### Automatic backups

- **The question** (Kind Question): title "Back up this PS2's saves at each Connect?"; body "Each time Loadout connects to this PS2, it copies the saves that are new or changed since their last backup to this PC, from its memory cards and OPL's game cards on its hard disk. It only reads them. The newest 5 backups of each save, and its first, are kept in Documents\PS2 Saves. The first time can take a few minutes; Loadout works as usual meanwhile. Settings can change this later."; buttons "_Back up at each Connect" (amber, the default) / "_Don't back up".
- Busy: "Backing up the PS2's saves · 3 of 12" / "New and changed saves, from memory card 1. Loadout only reads the cards."
- Done: Ok "The PS2's saves are backed up" / "3 new or changed, today at 14:05. Backups on this PC has them."; nothing changed: Ok "The PS2's saves are backed up" / "Nothing new or changed since 20 Nov 2026."
- Gave way: "Backing up the PS2's saves waits" / "Loadout Bay is installing games; the saves are backed up when it's done."
- A save failed: Warn "1 save couldn't be backed up" / "FINAL FANTASY X on memory card 1: <message>. The others are." The Logs page has the details.
- **Settings**: "Saves backups" note "Where Loadout keeps backups of memory card saves: the newest 5 and the first of each save, and whole cards until you delete them."; move question: title "Move the saves backups?", body "34 saves (12.4 MB) are backed up in %USERPROFILE%\Documents\PS2 Saves. Loadout moves them to the new folder, so Backups on this PC and Restore… keep working.", buttons "_Move them" / "Cancel". "Automatic backups" CheckBox "Back up the PS2's saves at each Connect", InfoTip "Loadout backs up a save when it's new or has changed since its last backup, from the PS2's memory cards and OPL's game cards on its hard disk, and keeps the newest 5 backups of each, and its first. It only reads the cards, and it waits while you install games or change the PS2.", note "For the PS2 at 192.168.77.2." or "Loadout asks the first time it connects to a PS2."

### Closing Loadout during a write

- Kind Warn, CancelIsDefault: title "Stop writing memory card 2?"; body "Loadout is copying saves to it. If it stops now, the save being copied is removed again; the ones before it stay."; buttons "_Stop and close" / "Keep copying".
- A format, or the one write of a card image (message, OK only): "Loadout is formatting memory card 2. Wait until it's done: stopping now could leave the card unusable." / "Loadout is writing OPL's card for Kingdom Hearts II. Wait until it's done: it takes a few seconds."
