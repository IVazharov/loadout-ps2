# PS2 Setup, part 3: Files

Date: 2026-11-27. Status: approved by the owner on 2026-11-27. Goes into 0.12.0, built after parts 1 and 2 (the owner's answer 4).

This is project 4 of console control: the USB stick in the PS2, the hard disk's partitions and both memory cards as plain files and folders, and making and removing partitions. It builds on project 1's design (`docs/superpowers/specs/2026-11-26-console-control-design.md`: Loadout Bay's path commands, the never-brick guard, Confirm writes that keep the old file as `.bak`), on part 1's page frame (`2026-11-27-ps2-setup-design.md`), and sits beside part 2, Memory cards (`2026-11-27-memory-cards-design.md`, being drafted at the same time), where cards appear as saves; here they appear as files. None of that is repeated here.

The owner's answers of 2026-11-27 (`.superpowers/sdd/2026-11-26-console-control-part-1/project-4-answers.md`, answers 1 to 8, where 5 refines 2) are binding, and so are the owner's answers to the novice-persona review (`novice-answers.md`; for this tab answers 5, 6, 9 and 10) and the answer on the 128 GiB line ("Fence installs, in 0.12.0"). The UX adviser's spec (`project-4-ux-advice.md`) gives the tab and its texts; texts in quotes are its words unless "Calls I made" says otherwise. Where they differ, the answers win. Project 1's design said making and removing partitions would never be in scope; the owner's answer 1 brings making and removing in. Resizing, formatting an existing partition and raw sector writes stay out.

**Updated 2026-11-27** after the builder check and the novice-persona review (`doc-updates.md`, the rulings in `progress.md`, `novice-ux-review.md`, `hdd-osd-128gib-report.md`): this design owns the partition rules and texts that project 5 follows; a card's saves are copy-to-PC only here; nothing holding saves goes without a copy; replaces keep a dated copy on this PC too; "Restore" is the way back everywhere; partition actions sit in a "Hard disk ▾" menu; the 128 GiB line is Task 2c's limit function; a card write is never called whole or nothing. "Open for the owner" at the end lists what is still the owner's to decide.

## Intent and why

The owner, on 2026-11-26: "If the bay can't control everything on the console, including installations, then make it capable of this." Loadout on the PC should do on the PS2 what today takes the controller and the TV, for Loadout's users and for the developer's own console tests, which should need no TV steps. The owner's hard rules stand: the console is never bricked, whatever way it was hacked, and a dangerous action comes after a modal warning.

Today, moving a file between the PC and the PS2's stick, a partition or a card means wLaunchELF on the TV, or pulling the stick and the hard disk. A stick a PC wrote often holds names the PS2's tools stumble on: PS2BBL's own release unpacks as `PS2BBL[05-10-2023]`. A hard disk collects partitions over the years: another tool's data, a leftover `+OPL2` once OPL's partition has moved (project 5), a half-made one after a power cut. Making a partition for files takes wLaunchELF's HDD manager on the TV.

The Files tab does this from the PC, as Explorer does it on the PC: browse, copy both ways (with drag and drop from Explorer), rename, delete, new folder, make and remove partitions. It asks first wherever the guard says so, keeps the old file on the PS2 when it replaces one, keeps a copy on the PC before it deletes, and never touches what the PS2 starts from.

## Goals

- A **Files** tab on PS2 Setup, the fourth: "OPL's settings | Start-up menu | Memory cards | Files". It lists the USB stick in the PS2, each hard disk partition Loadout Bay can open, and both memory cards (answers 3 and 4).
- **Browse like Explorer**: name, size, date; open a folder, go up; folders first.
- **Copy to this PC** (files and folders, whole), and **copy from this PC** (buttons, and drag and drop from Explorer). A replace asks first, the PS2 keeps the old file as `.bak` (answer 1), and Loadout keeps a dated copy of the old file on this PC (the rule for every write that keeps a `.bak`).
- **Rename, delete and new folder.** A delete asks, and Loadout copies what it deletes to this PC first, into `Documents\PS2 Files\Deleted` (answers 1, 6 and 8). Over 1 GB the question also offers "Delete without a copy", never for anything holding saves (novice answer 6).
- **Restore** is the way back (novice answer 9): "Restore" on a delete's result puts the deleted items back, and "Restore previous version…" on a file brings back its `.bak` or a dated copy from this PC.
- **A memory card's saves can be copied to this PC here**; changing and deleting them is Memory cards' work, one link away (novice answer 5). A card's other files work as anywhere else.
- **PC names the PS2 can't take** are changed before sending, and the question lists every change (answer 7).
- **Make partition…** (a name and an allowed size, prepared for files) and **Remove partition…** (any partition off the never list, after a modal warning naming it, its size and its file count, with the offer to copy its files first), in a "Hard disk ▾" menu and on a partition's right-click menu (novice answer 10). Nothing is made or removed on an APA-Jail disk (answers 1, 2, 4 and 5).
- **Read-only places and files show locked**, with the guard's reason.
- **Big copies show progress and Cancel.** The tab says that copies to and from the stick in the PS2 are slow.
- **Every name on the PS2 can be listed, copied, renamed and deleted**, also those a PC wrote with characters Loadout Bay's paths don't carry today (the UX advice's N1), so a copy before a delete is whole.
- Loadout Bay's new commands go through the guard, with host C tests, and an older Loadout Bay answers them `-ENOSYS`.

## Non-goals

- Saves as saves, cards' icons, card backups, card format (Memory cards, project 3). Here a card is files, and its saves are only copied to this PC.
- Games: installed and removed on Installed Games (answer 2). Game partitions aren't listed here, only counted.
- Resizing, growing or formatting an existing partition; making a partition of several pieces (see "Make partition…"); formatting the stick.
- Moving OPL to a bigger partition (project 5, which reuses this project's partition commands).
- Copying or moving between two places on the PS2 (Loadout Bay has no copy; rename stays within a folder). Copy to this PC and back does it.
- Dragging from Loadout out to Explorer (Explorer would wait on the PS2's slow reads inside the drag, and a cancel there leaves half files). Copy to this PC… does it.
- Opening or previewing a PS2 file on the PC.
- Folder sizes in the list (a walk per folder); they show in Delete's question.
- Files of 4 GiB or more: Loadout Bay's sizes and offsets are 32-bit, so they are listed but never copied.
- Dates on the USB stick (the UX advice's N14): FAT keeps local time without its zone.
- A way back beyond the PS2's `.bak` files and Loadout's copies on this PC (Restore uses those).
- Browsing while a copy runs.

## Anti-goals (a failure even if it works)

- Any change that can stop the PS2 from starting. Every change goes through the guard, whose Never list only grows here.
- A delete below 1 GB, or of anything holding saves, without a whole, size-checked copy on this PC first. A delete that says it copied first when it didn't.
- A replace, or a Restore, without a dated copy of the file it replaces on this PC (1 GB or less, and always for saves).
- A text that calls a memory card write whole or nothing: on a card Loadout Bay replaces a file by copy, delete and copy, so a cut there leaves the name missing or short, with its `.bak` whole.
- A partition removed that the never list keeps, or one whose loss stops the PS2 from starting.
- A new partition that breaks the partition list: placed past the APA area of an APA-Jail disk, past 128 GiB on a disk that Sony's software reads, or made where the driver would loop.
- A replace without the old file kept, or without a question.
- A name Loadout Bay makes that a PS2 driver would change (FAT drops a trailing dot, so `RESCUE.ELF.` would make `RESCUE.ELF`).
- A half-copied file left as if whole, on the PS2 or on the PC.
- A copy or delete whose result line says more than happened.
- Losing a way to start Loadout Bay without being told (project 2's rule: only the last way is refused).

## Constraints

- **The guard lives in Loadout Bay.** No client, old, broken or hand-made, gets past it. Make and remove partition are judged there too.
- **Protocol 8 stays.** New commands get new numbers; an older Loadout Bay answers `-ENOSYS`, which shows the tab's "Update Loadout Bay" card.
- **Names Loadout Bay makes** keep today's rules: 1 to 64 letters, digits, spaces, `_ . - + ( )`, never ending in `.` or a space; a file at most 59 bytes (26 on a card), so its `.part` and `.bak` fit; a name on a card at most 31 bytes; a whole path at most 255 bytes.
- **One backup.** Every commit keeps the old file as `<name>.bak` (one generation) on every device, so a replaced file still takes room until its `.bak` is deleted, and `.bak` files show in the list as the plain files they are.
- **Memory cards**: every change is Confirm ("Loadout asks before it changes a memory card."), a rename is a copy and a delete, a replace is copy, delete and copy (not whole or nothing), a folder can't be renamed (`-ENOTSUP`), room counts in 1 KiB clusters.
- **A connection per action.** Browsing reuses the page's connection; each change (a copy batch, a delete, a rename, a new folder, a Restore, a partition made or removed) runs on a fresh connection, so Loadout Bay's setup is fresh for it.
- **Build order.** The four designs (projects 2 to 5) are approved as a set; plans are written one project at a time, each after the previous one has landed: 2 → Task 2c (the Bay's launcher coverage and the 128 GiB limit function) → 3, whose plan starts with a shared Bay foundation task (this design's `%XX` name escapes and `PATH_TREE`, and Task 3's deferred `partition_list_end` fix) → 4 → 5. So by this project's plan, escapes and `PATH_TREE` are in the Bay, and command numbers and names come from real code.
- **The stick is slow.** The PS2's USB ports are USB 1.1; Loadout Bay writes there at about 1 MB/s (the reach study, §4.5).
- **32-bit sizes and offsets** in `PATH_READ` and `PATH_WRITE`.
- **APA**: a partition's size is a power of two from 128 MB; a single piece is at most `HDIOC_MAXSECTOR` (`2^ceil(log2(sectors/64))`: 1 GiB on a 40 GB disk, 8 GiB on 500 GB, 16 GiB on 1 TB); each piece starts on a multiple of its size, with `__empty` padding; freed space merges in pieces of at most 1 GiB; `HDIOC_FREESECTOR` is Sony's estimate (the partition-move study, §1).
- **ps2fs mounts one partition at a time** (`maxMount 1`); the Bay keeps one mounted between commands and unmounts it, flushed, at the connection's end.
- **The setup is read once per connection**, at its first path command. After a partition is made or removed, Loadout connects again.
- **Loadout's rules**: version `0.12.0-dev.N` per executable change; README in the same commit as every user-visible change (ReadmeTests); public text tone; the owner does nothing by hand; an independent UX agent reviews the built tab from screenshots; the owner's console only with the owner's OK.

## Approaches considered

- **A. Loadout Bay's path commands plus new partition commands; the copy logic on the PC (chosen).** Browsing and copying use the Bay's existing path commands (`PATH_LIST`'s successor, `PATH_READ`, `PATH_WRITE`/`PATH_COMMIT`, `PATH_MKDIR`, `PATH_RENAME`, `PATH_DELETE`), which the guard already judges. New Bay commands make a partition (and prepare it for files with PFS) and remove one, both through the guard, with host C tests. Loadout on the PC does the rest: the copies, the PS2-safe names, the room checks, the copy before a delete. It reuses what projects 1 to 3 built, keeps the PC's rules testable in Core, and gives project 5 the partition commands it needs.
- **B. Loadout writes the hard disk itself, plugged into the PC by USB (not chosen).** The reach study (§4.4) ruled it out: raw APA and PFS writes to `\\.\PhysicalDriveN` with administrator rights, a wrong disk can be overwritten, Loadout would need its own PFS writer, and it gives up the network edge. It also leaves the stick and the cards out.
- **C. A generic FTP server in Loadout Bay (not chosen).** Every FTP client could write anything: no guard, no Confirm marks, no reasons shown, no `.bak`.

## Facts the design rests on

Most come from the UX advice, section 0, checked against the Bay's code; "(new)" marks what I added.

- **Names `PATH_LIST` leaves out.** It lists only names inside the path rules and doesn't count the rest (`paths_list` in `ps2/src/paths.c`). On a stick written by a PC that is common: `PS2BBL[05-10-2023]`, `Tom & Jerry`, `Pokémon`, `!README`. A folder delete already removes such names inside a folder, judged with `_` for each character a path can't carry (`paths_walk_class`), but they can't be listed or read, so a copy before a delete can't be whole today.
- **A launcher's setting that names such a path makes the setup "unparsed"** (new: `launchers.c` `parse_lines` → `config_unparsed`), so every `.ELF` and `.IRX` then needs a yes.
- **USB stick dates are 0** in `PATH_LIST` (FAT keeps local time without its zone).
- **The stick's free space can't be read today** (new). ps2sdk's FAT driver (`bdmfs_fatfs`, ps2sdk master) has no call for it: its devctl knows only stopping a unit, and its ioctls rename, give a cluster, an LBA, the driver's name, a chain check, a fragment list and the device number. Cards have `mcGetInfo`, PFS partitions `PDIOC_ZONEFREE` × `PDIOC_ZONESZ` (`files_partition_space` already does it for any partition).
- **APA journal** (new: done). The vendored driver replays its journal at start again and refuses a partition at the end of a list that doesn't end on 128 MB (`ps2/third_party/ps2sdk-apa/README.md`, Task 3, 0.12.0-dev.26). With it, the study's power cuts while making a partition left 0 of 95 broken chains (7 of 95 before). The UX advice's N7 prerequisite is met.
- **The list's end is under-counted** today when a partition has an empty name (`partition_list_end` in `install.c`, Task 3's deferred minor). The shared foundation task fixes it before anything here uses it.
- **Partitions of several pieces** (new). ps2sdk's disk check, which HDD checkers use, reports every multi-piece PFS volume as damaged and its repair damages it, until ps2sdk PR #976 lands (the study, §1); OPL also stops using VMCs past 5 pieces.
- **Making a partition for files** (the study, §4): `fileXioOpen("hdd0:<name>,,,<size>,PFS", FIO_O_RDWR | FIO_O_CREAT)`, close, then `fileXioFormat("pfs:", "hdd0:<name>", {8192, 0x2d66, 0})`, OPL's own arguments (8 KiB zones). Removing one: `fileXioRemove("hdd0:<name>")`, which takes its pieces along.
- **Partition names**: at most 32 bytes. OPL uses only the partition `conf_hdd.cfg` names; a leading `+` decides only that OPL's folders sit at the root. So a new partition isn't seen by OPL whatever its name, and `+` is a custom.
- **`__common/OPL/conf_hdd.cfg` names OPL's partition** (the study, §2). Without it OPL falls back to `+OPL` without a word, and a bad one makes OPL create a new 128 MB partition. Today the guard keeps all of `__common` Never ("Loadout can't change this place yet."); opening `__common` to files (answer 5) would make that file Free (new).
- **Sony's software and 128 GiB** (`hdd-osd-128gib-report.md`): Sony's 28-bit hard disk driver, used by an original HDD-OSD (1.00J, 1.00U, 1.10U) under Free HDBoot or Sony's MBR and by original PSBBN, hangs once the partition list reaches past sector 268,435,456. HOSDMenu, the 48-bit HDD-OSD copies and PSBBN Definitive's full install aren't affected. The owner's answer: fence it in 0.12.0. Task 2c builds one host-tested limit function for it (below), which this project uses.
- **A PFS mount writes its log sector even read-only** (the study, §2), as OPL does at every start. The Bay already mounts `__system`, `__sysconf` and `__common` so.
- **The guard's reasons are plain English** (guard.c), shown as given, so the PC never words a refusal differently from the Bay.
- **A replace is two steps on every device** (new): the old file becomes `.bak`, then `.part` takes the name (two renames on PFS and the stick; copy, delete and copy on a card). A cut between them leaves the name missing (or, on a card, short), with `.bak` and `.part` whole.

## The Files tab

### Where it sits

- The fourth segment of PS2 Setup's tabs, after Memory cards. It shares the page's title, summary, Connect / Connect again, Cancel and status panel. Nothing Files-specific goes into the command bar but the frame's own Cancel, which now also stops a copy.
- **The page's one read** adds, for this tab: the partition list (`PART_LIST`), and the free space of the stick, both cards and each partition Loadout may change (`PLACE_SPACE`, or project 3's card command for the cards if it gives the same). Folder contents are read only when a place or folder is opened. If this part fails, the Files tab shows its error and the other tabs still work.
- **Opens on** the place used last this session; the first time, on the USB stick if one is in the PS2, else OPL's partition, else memory card 1.
- **Files changes things at once** (no Save bar): each action asks only when it must, and its result goes to the page's status panel. So the Files segment never carries the frame's unsaved-edits dot, and its actions don't touch another tab's unsaved edits (they run on their own connections and read nothing again for the other tabs).
- **The rail's activity line**, as project 3 gives card jobs: while a copy, a delete or a partition change runs, the rail shows it on every page, as a link to the Files tab: "Copying to the USB stick in the PS2 · 3 of 12", "Copying to this PC · 3 of 12", "Deleting from +OPL", "Making the partition +FILES", "Removing the partition +OPL2". A copy to the stick runs for minutes.
- A Loadout Bay without the Files commands (`PATH_BROWSE` answers `-ENOSYS`): the tab's card "Update Loadout Bay to see the PS2's files" / "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its files." [Update Loadout Bay].

### Sketch

```
PS2 SETUP                                                    FREE HDBOOT · OPL 1.2 BETA
[OPL's settings | Start-up menu | Memory cards | Files]                   [Connect again]
┃ ✓ The PS2 starts with Free HDBoot
┃   Loadout Bay 0.12.0 at 192.168.77.2 · OPL 1.2 beta reads its settings from the hard disk
 [Copy to this PC…] [Add from this PC ▾] [New folder…] [Rename…] [Delete…]
 PLACES                       │ [↑]  +OPL › APPS › wLaunchELF          3.8 MB free of 128 MB
▌USB stick         7.4 GB free│   NAME                                 SIZE    CHANGED
 Memory card 1     2.1 MB free│   ▸ CFG                                        20 Nov 2026 14:02
 Memory card 2         No card│     BOOT.ELF                         1.2 MB    26 Nov 2026 09:15
 HARD DISK · 412 GB FREE  [▾] │     BOOT.ELF.bak                     1.2 MB    20 Nov 2026 14:02
 +OPL              3.8 MB free│     title.cfg                        40 bytes  20 Nov 2026 14:02
 __common          120 MB free│
 +MEDIA             12 GB free│
 🔒 PS2's own partitions · 3 ›│
 57 games      Installed Games›│
                              │   4 items                Drop files here to copy them to wLaunchELF.
```

- **Places pane**, 220 px, fixed, the full height. The partition actions are in the HARD DISK heading's "Hard disk ▾" menu button (novice answer 10), so nothing is docked under the places.
- **File area**: a header row (Up, breadcrumb, free space), an optional note line, the list, a footer line.
- At the window's minimum width (960, so about 710 px of content) the file area keeps about 470 px: NAME takes the rest, SIZE 80, CHANGED 140.

### The places pane

One line each (28 px): the name at the left, a short muted detail at the right. A ListBox, single selection; selecting a place opens it (Up and Down move through places and open them).

| Row | Name | Right-hand detail | Tooltip |
|---|---|---|---|
| USB stick in the PS2 | "USB stick" | "7.4 GB free"; "None" when there is none (dim) | "The USB stick in the PS2: 7.4 GB free of 7.5 GB. Copies to and from it are slow: the PS2's USB ports are an old, slow kind." |
| Card in slot 1 / 2 | "Memory card 1", "Memory card 2" | "2.1 MB free"; "No card" (dim) | "Memory card 1: 2.1 MB free of 7.8 MB." |
| Heading | "HARD DISK · 412 GB FREE" (Text.Label, AppLabel; the free part is `FREE_SPACE`'s number, as Installed Games shows it, counted below Task 2c's limit), with the "Hard disk ▾" menu button at its right | | "Free for new partitions. Partitions Loadout Bay can't open, such as Linux's, and the disk's start sector aren't listed." |
| OPL's partition (first) | its name, "+OPL" | "3.8 MB free" | "OPL's partition: OPL keeps its apps, art, game settings and memory cards here. 3.8 MB free of 128 MB." |
| OPL's previous partition, after a move (second; project 5's record names it) | its name, "+OPL" | "OPL's backup · 128 MB" | "OPL's previous partition: OPL used it until 27 Nov 2026. Loadout keeps it as it was, as a backup. 3.8 MB free of 128 MB." |
| `__common` (next) | "__common" | "120 MB free" | "__common: 120 MB free of 128 MB. OPL and other programs keep settings here." |
| Other partitions Loadout may change, by name (`+MEDIA`, `+OPL2`) | the name | "12 GB free" | "+MEDIA: 12 GB free of 16 GB." |
| A partition that isn't prepared for files (another tool's, or one a power cut left half made) | the name | "Can't be opened" (muted) | "Loadout Bay can't open this partition: it isn't prepared for PS2 files." |
| Read-only partitions, folded into one row: `__system`, `__sysconf`, `__net`, `__contents`, `__.POPS*`, any other `__` name but `__common`, `PP.*` partitions that hold files (such as `PP.FHDB.APPS`) | lock glyph + "PS2's own partitions · 3" | "›"; opened, a row per partition, indented, each "Read only" | "Partitions the PS2's own system and other programs keep. Loadout only reads them." Each partition's row: the guard's reason |
| Games | "57 games" | "Installed Games ›" (LinkButton look) | "Games are installed and removed on Installed Games." Enter or a click opens Installed Games. |

**Order**: the stick, memory card 1, memory card 2, then under HARD DISK: OPL's partition, OPL's previous partition (after a move), `__common`, the other partitions by name (those that can't be opened among them), the folded read-only row, the games row. The folded row opens and closes with a click, Enter, or Right and Left, and stays as it was left for the session.

**An APA-Jail disk** (PSBBN Definitive): files change only in OPL's partition, as project 1 set it. Every other partition opens to browse and copy to this PC, read only, with the reason "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition."

- **Left out**: `__mbr` (no files), `__empty` (free space, counted in the heading), sub-partitions, partitions that aren't PFS and that Loadout may not remove (`__linux.*`), and HDL game partitions (counted in the games row).
- **With no hard disk**, the heading with its menu, the partitions and the games row are hidden.
- **A FreeMcBoot multi-install card** follows project 3's guard change (its answer 7): FreeMcBoot's own folders and files show locked, ordinary saves are files like any other. Until that change is in the Bay, the whole card shows the lock and "Read only", with the guard's reason.
- A card or partition with boot files isn't locked as a whole; only those files and folders are (lock glyphs in the list).

**The "Hard disk ▾" menu** (a small plain menu button at the HARD DISK heading's right, tooltip "Make or remove partitions"; novice answer 10). Its items, disabled ones with their reason as the tooltip (shown while disabled) and, for the selected partition, the same reason in muted text under the item:

- **"_Make partition…"**: enabled while connected and idle, except:
  - On an APA-Jail disk: disabled, "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it."
  - With no size that fits: disabled, "The hard disk has no room for a new partition."
- **"Remove _partition…"**: enabled only while the selected place is a partition that can be removed ("Remove partition…" below). Otherwise disabled, with why: "Select a partition on the hard disk to remove it.", or the partition's refusal line.

A partition row's right-click menu has "Remove partition…" too (with the same rule), and on OPL's partition project 5's "Change OPL's partition size…", on the previous partition its "Switch OPL back to +OPL…". The menu button is plain, never amber.

### The file area

**Header row**

- **Up**: an icon button, 28×28, "↑", tooltip "Up one folder (Backspace)"; disabled at a place's top folder.
- **Breadcrumb**: the place's name, then each folder, joined by " › ". Each part is a LinkButton that opens it; the last is plain text. A long path drops parts from the left as "… ›".
- **At the right**, muted: "3.8 MB free of 128 MB" (the place's free space and size, as read; refreshed after each change). On OPL's partition it goes on with project 5's link, "3.8 MB free of 128 MB · Change size…"; on OPL's previous partition, "· Switch OPL back to +OPL…".

**Note line** (under the header, only when it says something; one at a time, in this order; muted, Text.Detail, with a small icon where named):

1. Locked place or folder (lock icon): "Read only. " + the guard's reason, such as "Read only. The PS2 starts from these files, and changing them can stop it from starting."
2. Names left out (rare once the Bay's N1 change is in; AppWarn): "2 items here have names Loadout Bay can't use, so they aren't shown." The sentence ends with ", and this folder can't be deleted until they're renamed on a PC." while Delete's rule below applies.
3. A save on a card, or a folder inside one (a folder at a card's top holding `icon.sys`): "This folder is a save: here it can be copied to this PC. Memory cards changes and deletes saves, and keeps a backup you can restore." with a LinkButton "Go to Memory cards" (switches tab, same card and save).
4. A card's `OPL` folder, or a folder a launcher starts or loads a file from (the folders project 3 says other tabs own): "OPL keeps its settings in this folder. The OPL's settings tab changes them." / "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first." (project 3's words), with the link to that tab.
5. A card's top folder: "Saves show with their names and icons on Memory cards." with the "Go to Memory cards" link.
6. OPL's previous partition (project 5): "OPL used this partition until 27 Nov 2026 and uses +OPL2 now, so OPL doesn't see what changes here."

The stick has no note line of its own: its tooltip, the copy question and the progress line say it is slow.

**The list**

- ListView, GridView look as on Apps, **extended selection** (Ctrl, Shift, Ctrl+A). Columns "Name", "Size" (right-aligned), "Changed".
- **Folders first**, then files, each by name (case-insensitive). The headers sort as on Installed Games (`GameColumnSort`); folders stay first whatever the sort.
- **Name cell**: a folder glyph for folders; a lock glyph before an item the guard never lets change; nothing for an item that will only ask first. Names show as they are on the PS2, `[`, `é` and `.bak` included.
- **Size**: "40 bytes", "512 KB", "1.2 MB", "3.4 GB" (the Apps page's formatter); a file of 4 GiB or more reads "4 GB or more". Folders have no size.
- **Changed**: "26 Nov 2026 09:15", in this PC's time (the Bay sends UTC). Empty on the USB stick, and the header's tooltip there says "The USB stick doesn't tell when its files changed."
- **Unfinished copies**: a `<name>.part` Loadout Bay couldn't remove (a stick pulled during a copy, a lost connection) shows muted, its Changed cell reading "Unfinished copy" (tooltip "A copy that stopped part-way. Delete it to free its room."). A Delete… whose selection holds only such files needs no PC copy (their file is whole elsewhere, or never was), and says so.
- **Opening**: double-click or Enter on a folder opens it; on a file they do nothing.
- **Empty texts**: "This folder is empty. Drop files here, or use Add from this PC." (a folder that takes files); "This folder is empty." (read only); "Reading the folder…" (while read, after 300 ms).
- **Context menu** on rows: "_Open" (folders only), "_Copy to this PC…", "Re_name…" (F2), "_Delete…" (Del), and on a file with a `.bak` beside it or a dated copy on this PC, "Restore previous _version…". On the empty area: "Add _files from this PC…", "Add a f_older from this PC…", "Ne_w folder…"; the empty area's tooltip: "Files move between places on the PS2 by way of this PC: Copy to this PC, then add them where you want them."

**Footer line**

- Left, muted: "4 items", or "3 of 12 selected · 4.2 MB" (the selected files' size; with folders in it, "3 of 12 selected").
- Right, muted, only while the folder takes files: "Drop files here to copy them to wLaunchELF." (the open folder's name; "to the USB stick", "to memory card 1", "to +OPL" at a place's top).
  - While files are dragged over a folder that takes them: "Copy to wLaunchELF", in AppAccent.
  - Over a locked target: "Can't copy here: " + the guard's reason, in AppWarn.
- After a copy to this PC or a delete, a LinkButton **"Show on this PC"** sits at the right until the next action; it opens Explorer at the copy. After a delete with a copy, **"Restore"** sits beside it (below, "Restore").

### Actions

The tab toolbar: one row above both panes, left-aligned, plain buttons, disabled rather than hidden so nothing jumps; every disabled one has a tooltip saying why. Everything is off while a copy, delete, rename or partition change runs.

| Button | Enabled when | Disabled tooltip |
|---|---|---|
| "_Copy to this PC…" | one or more items selected | "Select files or folders to copy to this PC." |
| "_Add from this PC ▾" (menu: "_Files…", "A f_older…") | the open folder takes files (`PATH_BROWSE`'s class for new entries) and isn't in a card's save or owned folder | the guard's reason, the card folder's tooltip below, or "Wait for the copy to finish." |
| "Ne_w folder…" | the open folder takes new folders, as above | the guard's reason, or the card folder's tooltip |
| "Re_name…" | exactly one item selected, and it may be renamed | "Select one file or folder.", "A memory card can't rename a folder.", the card folder's tooltip, or the guard's reason |
| "_Delete…" | one or more selected, none of them locked or in a card's save or owned folder, and Delete's rules allow it | "Select files or folders to delete.", "BOOT is read only: " + reason, the card folder's tooltip, or a rule's line below |

**A memory card's saves and owned folders** (novice answer 5, one Core rule shared with project 3's "Folders the other tabs own"): a save (a folder at a card's top holding `icon.sys`) and everything in it, the card's `OPL` folder, and a folder a launcher starts or loads a file from can only be copied to this PC here. Rename, Delete, Add from this PC and New folder are off on them and inside them, with the tooltips "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.", "OPL keeps its settings in this folder. The OPL's settings tab changes them." and "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first." A card's other files and folders work as anywhere else, behind the card's Confirm. A drop onto a save folder isn't taken, with the first tooltip in the footer.

#### Copy to this PC…

1. **The Windows folder dialog**, titled "Choose where to copy 3 items on this PC". It starts in the folder used last (kept in Loadout's settings); the first time, in `Documents\PS2 Files`, which Loadout makes if needed.
2. Loadout counts what is selected, folders whole (`PATH_TREE`), and checks:
   - **Room on the PC.** Without it nothing is copied: Error "There isn't room on this PC's drive C:" / "The copy needs 1.4 GB, and 0.9 GB is free there. Nothing was copied."
   - **Files of 4 GB or more**, which aren't copied (named in the result).
3. **Names already in that PC folder** bring one question (QuestionDialog, Kind Question): title "Replace 2 files on this PC?"; body "These are in Documents\PS2 Files already."; Picker "Already on this PC" with "Replace them (the old ones go to the Recycle Bin)", "Keep both (the copies get (2) in their names)" and "Skip them"; the names as items; buttons "_Copy" / "Cancel". A drive without a Recycle Bin says "(the old ones are deleted for good: this drive has no Recycle Bin)", as the Backup page does.
4. **PS2 names Windows can't take** (`AUX`, `con.txt`, a trailing dot; two card names that differ only in case) get `_` in front, or " (2)" for the second, and are named in the result.
5. **Copying**: "Progress, Cancel". Each file goes to `<name>.part` on the PC and takes its name once its size matches what the Bay listed.
6. **Done**: Ok "Copied 3 items to this PC" / "In Documents\PS2 Files." "Show on this PC" shows in the footer.

#### Add from this PC (menu, and drops from Explorer)

**Where things land**: the toolbar menu, the empty-area menu and a drop on the list's empty part: the open folder. A drop on a folder row: inside that folder (the row highlights). A drop on a place row: that place's top folder (the row highlights).

**Drops that aren't taken** (the cursor shows "none", and the footer says why while hovering): a locked target ("Can't copy here: " + reason); while busy ("Wait for the copy to finish."); something that isn't files or folders on this PC's drives ("Loadout copies files and folders from this PC's drives. Extract them first."); a place with no device ("No USB stick is in the PS2.").

**Before anything is sent**, Loadout walks what was dropped or picked and settles every item:

- Its PS2 name ("Names from this PC", below).
- Its class: one `PATH_CLASSES` request for every item, nested ones included, so the question knows what asks first or is refused.
- Whether that name is taken on the PS2 (the folder's listing; a folder already there is walked too).
- Its size, against the place's free room. Each replace counts its new size, as the PS2 keeps the old file as `.bak`; an older `.bak` it replaces gives its room back. A card counts 1 KiB clusters and one more per file for its entry; a PFS partition counts whole zones (`PLACE_SPACE`'s unit). **In OPL's partition**, the room Loadout keeps for Loadout Bay's next update (`AppInstaller.LoadoutBayUpdateRoom`, as the Apps page does) isn't counted as free.
- For each replace, the room on this PC for a dated copy of the old file (below).

**Without room**, nothing is sent: Error "There isn't room on the USB stick" / "These need 1.4 GB, and 1.1 GB is free there. Nothing was copied." A replace adds: "Files the PS2 replaces stay as .bak files, so they need room too." In OPL's partition: Error "There isn't room in +OPL" / "These need 1.2 MB. +OPL has 3.8 MB free, and Loadout keeps 3.5 MB of it for Loadout Bay's updates. Nothing was copied.", with project 5's link "Change OPL's partition size…" (every doesn't-fit message has it, novice answer 7).

**The old file of a replace is copied to this PC first** (the rule for every write that keeps a `.bak`): into `Documents\PS2 Files\Replaced\2026-11-27\<place>\<path on the PS2>`, laid out as the Deleted folder is, before the new file is sent; its size is checked as a delete's copy is. When the old files of a copy come to more than 1 GB in all and hold no saves, the copy question offers to replace without that PC copy (below); saves (`.bin` cards in OPL's `VMC` folder, on the hard disk or the stick) are always copied first.

**No question** when every item is new, nothing needs a yes, no name changes and the target isn't a memory card: the copy starts at once, as Explorer does. **Otherwise exactly one question**, the copy question.

#### The copy question (one dialog, whatever the mix)

- Title: "Copy 12 items to APPS in +OPL?" (one item: "Copy BOOT.ELF to wLaunchELF in +OPL?"). Places in words: "APPS on the USB stick" ("the USB stick" at its top); "BASLUS-20675 on memory card 1" ("memory card 1"); "APPS in +OPL" ("+OPL").
- Body, one sentence per case, only those that apply, in this order:
  - "3 of them are on the PS2 already."
  - "2 names change, as the PS2 can't take them as they are."
  - "2 of them change files the PS2 needs, so Loadout asks first."
  - "1 can't be copied."
  - "Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."
  - Over 100 MB to the stick: "The USB stick in the PS2 is slow, so this can take a while."
- **Picker** (only with taken names) "Already on the PS2": "Replace them (the PS2 keeps each old one as .bak, and this PC a copy)" (first, selected) and "Skip them". When the old files come to more than 1 GB and hold no saves, three options: "Replace them, with a copy of the old ones on this PC first (2.4 GB, which can take a while)" (first, selected), "Replace them (the PS2 keeps each old one as .bak, and this PC no copy)" and "Skip them".
- **Items**, one per affected item, grouped in this order:
  - "Replaces BOOT.ELF · 1.2 MB of 20 Nov 2026 → 1.3 MB of 26 Nov 2026" (no dates on the stick; with "Skip them" these read "Skips BOOT.ELF")
  - "Asks first: OPNPS2LD.ELF · A launcher starts this file."
  - "Renamed: PS2BBL[05-10-2023] → PS2BBL(05-10-2023)"
  - "Not copied: RESCUE.ELF · The PS2 would start from this file on a USB stick, so Loadout doesn't make it."
  - "Not copied: movie.mkv · The PS2 takes files under 4 GB."
  - "Not copied: Videos · A folder of that name is there." (a file onto a folder, or a folder onto a file)
  - "Not copied: a\b\…\clip.avi · Its path is too long for the PS2."
  - "Not copied: BASLUS-20675 · Saves are added on the Memory cards tab." (a drop that would land in a card's save; the drop itself isn't taken, so this shows only for an item nested in a merged folder)
- A folder already there is **merged**, as Explorer does: its files are judged one by one, and the item names the folder once ("Replaces 3 files in CFG").
- **Kind**: Warn with CancelIsDefault when any item asks first or the target is a memory card; else Question with Copy the default. Buttons "_Copy" / "Cancel".
- When nothing can be copied it is a message: title "Nothing can be copied here", the "Not copied" items, button "OK".
- The confirmed flag goes only with the items this dialog listed under "Asks first", or with every item when the target is a card.

#### Names from this PC the PS2 can't take (answer 7)

Loadout makes each name fit before the question, so no item fails part-way for its name:

- `[` and `{` become `(`; `]` and `}` become `)`.
- An accented letter becomes its plain letter (é → e), by Unicode decomposition; a letter with no plain form becomes `_`.
- Any other character outside letters, digits, spaces and `_ . - + ( )` becomes `_`.
- Trailing dots and spaces go.
- A name longer than the place allows (59 bytes for a file, 64 for a folder; on a card 26 for a file, 31 for a folder) is shortened before its extension.
- When the new name is taken (in the folder on the PS2, or by another item of the same copy), " (2)" is added (then 3, …), within the same limits.
- Each change is listed as "Renamed: A → B" in the copy question. A path still over 255 bytes is "Not copied".

#### Rename…

- QuestionDialog with Text. Title "Rename BOOT.ELF"; label "New name"; it starts with the current name, the part before the extension selected. Buttons "_Rename" / "Cancel".
- **A name Loadout Bay couldn't make** (one with `[` or `é`, from a PC) starts with its fitted form (the rules above), with the muted note "The PS2 takes letters, digits, spaces and _ . - + ( ) in new names." This is how such a name is put right.
- **Typing**: the box takes only the characters a name may have; a refused character shows "Names on the PS2 take letters, digits, spaces and _ . - + ( ) only." MaxLength is the place's limit.
- **Check notes** (QuestionText.Check; Rename off while one shows in AppWarn): "There's a file named wLE.ELF here already." / "There's a folder named APPS here already." (any case counts as taken, except the item's own name in another case on the hard disk or the stick, which the Bay allows); "A name can't end with a dot or a space."; nothing typed: off, no note.
- **On a memory card** (a file; folders can't be renamed): Kind Warn, CancelIsDefault, body "A memory card can't rename, so Loadout Bay copies BOOT.ELF to its new name, then deletes the old one. It needs room for one more copy: 1.2 MB. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."
- **An item that asks first** (a file a launcher starts, a launcher's or OPL's settings file, Loadout Bay's own file): Kind Warn, CancelIsDefault, and the body names what stops working: "A launcher starts this file. Under a new name, its menu item no longer finds it." (the guard's reason first, then the consequence).
- **The last way to start Loadout Bay** (project 2's rule, in Core): refused before the dialog, status Warn "BOOT.ELF keeps its name" / "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first."
- Done: the item stays selected under its new name; status Ok "Renamed BOOT.ELF to wLE.ELF" / "In wLaunchELF in +OPL."

#### Delete… (asks; Loadout keeps a PC copy first)

**Counting first.** Loadout asks `PATH_TREE` for every selected item: files, folders, bytes, names left out, files of 4 GiB or more, and the strictest class a delete gets. A count of more than a second shows Busy "Counting what's in CFG" / "Loadout Bay at 192.168.77.2." with Cancel.

**Which choices** (answer 6, with novice answer 6; the size is the whole selection's bytes, in the GB Loadout shows):

| The selection | The copy can be whole | The copy can't be whole (names left out, a file of 4 GB or more) |
|---|---|---|
| 1 GB or less | Copy to this PC, then delete: no choice to make | Delete is off: "Loadout can't copy 2 files in this folder to this PC first, as their names have characters Loadout Bay can't use." (or "…as Movies\film.mkv is 4 GB or more.") |
| More than 1 GB, holding no saves | Choices: "Copy them to this PC, then delete them (4.2 GB, which can take a while)" (first, selected), "Delete them without a copy (this can't be undone)" | Only "Delete them without a copy (this can't be undone)", with the line "Loadout can't copy all of them to this PC first: Movies\film.mkv is 4 GB or more." |
| More than 1 GB, holding saves | Copy to this PC, then delete: no choice to make | Delete is off, with the line above |

**Holding saves** means OPL's `VMC` folder (in OPL's partition, OPL's previous partition, or at the stick's root, where OPL keeps it for USB games) or any `.bin` card in it, or a folder that holds one. A card's saves aren't deleted here at all.

**The question** (QuestionDialog, CancelIsDefault):

- Title: "Delete BOOT.ELF from the PS2?" or "Delete 3 items from the PS2?"
- Body with the copy: "Loadout first copies them to this PC, into Documents\PS2 Files\Deleted\2026-11-27\+OPL\APPS\wLaunchELF, then deletes them from wLaunchELF in +OPL. Restore on the result line puts them back."
- Body with the two choices: "3 items, 4.2 GB. Loadout can copy them to this PC first, into Documents\PS2 Files\Deleted\2026-11-27\+OPL\APPS, or delete them without a copy." and the choices as ChooseItem.
- Items: "BOOT.ELF · 1.2 MB", "CFG · a folder, 12 files, 40 KB". In OPL's partition, OPL's own folders say what OPL loses: "VMC · OPL's memory cards: the saves of 14 games", "ART · the covers OPL shows", "CFG · each game's OPL settings", "THM · OPL's themes", "APPS · the apps in OPL's Apps tab".
- Kind Question; Warn when an item asks first, the place is a card, an item is one of OPL's own folders, or "Delete without a copy" is offered. The body adds the matching lines:
  - A card: "Loadout Bay changes memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."
  - A file the Bay keeps (Confirm by itself), as an item: "OPNPS2LD.ELF · A launcher starts this file. Its menu item stops working; the PS2 keeps the file as OPNPS2LD.ELF.bak."
- Buttons "_Delete" / "Cancel".

**Rules** (they make a broken promise impossible):

- Nothing is deleted until the whole PC copy is there and each file's size matches the Bay's.
- No room on the PC for the copy: Error "There isn't room on this PC's drive C:" / "The copy needs 1.4 GB, and 0.9 GB is free there. Nothing was deleted." (Over 1 GB without saves, the question can be asked again and "Delete without a copy" chosen.)
- The last way to start Loadout Bay (project 2's rule): Delete is off, "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first."
- A folder is deleted with one `PATH_DELETE` (no Cancel once it runs).
- Done: Ok "Deleted 3 items from wLaunchELF in +OPL" / "Their copy is on this PC, in Documents\PS2 Files\Deleted\2026-11-27\+OPL\APPS\wLaunchELF." (without a copy: "They're gone from the PS2."). "Show on this PC" and "Restore" show in the footer. After a delete, the next item is selected.

#### New folder…

- QuestionDialog with Text. Title "New folder in APPS on the USB stick" (or "…in +OPL", "…on memory card 1"); label "Name"; it starts with "New folder" ("New folder (2)" when taken). Buttons "_Make folder" / "Cancel".
- Same typing rules and check notes as Rename (folder limits: 64 bytes, 31 on a card).
- **On a card's top folder**: Kind Warn, CancelIsDefault, the note "A folder here shows among the saves in the PS2's own browser." and the card sentence ("Leave the card in the PS2, and the PS2 on, until Loadout says it's done."). (Builder check: if the PS2's browser shows a folder without `icon.sys` as damaged data, the note says "The PS2's own browser shows a folder here as damaged data, as it has no save icon.")
- Done: the new folder is selected, not opened.

### Copies kept on this PC (answer 8)

- Copies before a delete go to **`Documents\PS2 Files\Deleted`**, in a folder per day and place, with the PS2's folders kept below: `Deleted\2026-11-27\USB stick\APPS\…`, `Deleted\2026-11-27\Memory card 1\…`, `Deleted\2026-11-27\+OPL\APPS\…`. A removed partition's files go to `Deleted\2026-11-27\+OPL2\…`.
- Copies of what a replace or a Restore writes over go to **`Documents\PS2 Files\Replaced`**, laid out the same way.
- An item already in that day's folder (deleted or replaced twice the same day) gets " (2)" (then 3, …) on its own name, and the question and the result name the folder it went to. Nothing there is ever replaced or merged.
- A place name Windows can't take as a folder gets the same `_` as Copy to this PC's names.
- **Settings**, Backups section, beside project 3's saves row: a row "Files backups", the folder `Documents\PS2 Files` that holds `Deleted` and `Replaced`, a "Change…" button (the Windows folder dialog) and the note "Loadout copies what it deletes or replaces on the PS2 here first. It never deletes these copies itself."
- Loadout never deletes these copies itself. The result line's "Show on this PC" opens the folder.

### Restore

The way back is "Restore" (novice answer 9), one click from the result that needs it:

- **"Restore" after a delete** (a LinkButton beside "Show on this PC", while connected and until the next action): puts the deleted items back where they were, from their copy in `Deleted`, through Add from this PC's own flow (its room check and, if anything is in the way now, its one question). Done: Ok "Restored 3 items to wLaunchELF in +OPL" / "From their copy on this PC, which stays there."
- **"Restore previous version…"** (a file's right-click menu, with a `.bak` beside it or a dated copy in `Replaced`): a QuestionDialog with a Picker "Version": "Before the last change (the PS2's .bak) · 1.2 MB of 20 Nov 2026" first, then the dated copies on this PC, newest first, "Copy on this PC · 26 Nov 2026 09:15 · 1.2 MB". Kind as for a replace of that file (Warn with CancelIsDefault when it asks first or is on a card). Buttons "_Restore" / "Cancel". It is a replace: the PS2 keeps the current file as `.bak`, and this PC a dated copy of it. Done: Ok "BOOT.ELF is restored" / "The version of 20 Nov 2026. The one it replaced is kept."
- **Partitions** have no Restore: a removed partition's files are in `Deleted`, and Add from this PC puts them in a new one.

### A write cut short

A replace is two steps on every device, and on a card three (Facts). When the connection is lost, the stick or card comes out, or the PS2 goes off while Loadout Bay replaces a file, the name can be missing (or, on a card, short) while its `.bak` and `.part` are whole. Loadout keeps a record of each change while it runs (in `data\loadout.sqlite`, as project 3's card jobs do), and at the next Connect, for a record left open:

- The name is whole (the size the record expects): the record is closed, nothing shown.
- Otherwise: Warn "BOOT.ELF on memory card 1 wasn't written whole" / "The PS2 went off or the card came out while Loadout Bay wrote it. Its previous version is still there." with the button "Restore previous version", which writes the `.bak` (or, without one, the dated copy on this PC) back over the name. The leftover `.part` lists as "Unfinished copy".
- A new file that was cut short leaves only its `.part`, listed as "Unfinished copy".

## Partitions

### Make partition…

- QuestionDialog with Text and Picker together.
- Title: "Make a partition"
- Body: "A new partition on the hard disk, prepared for files, so PS2 programs such as wLaunchELF can use it right away. OPL uses only its own partition, +OPL, so it doesn't list what you put here. Keep the PS2 on until Loadout says it's done."
- **Text "Name"**: it starts with "+FILES" ("+FILES2" when taken), all selected. The box takes only letters, digits and `+ _ . -`, MaxLength 32. Notes (AppWarn, Make off):
  - "Names that start with __ are the PS2's own partitions."
  - "Names that start with PP. are games' partitions."
  - "The hard disk has a partition named +FILES already." (any case)
  - "A name can't end with a dot."
  - A name that is fine gets the muted note "PS2 programs find it as hdd0:+FILES."
- **Picker "Size"**: only the sizes that fit now, from `PART_LIST`: "128 MB", "256 MB", "512 MB", "1 GB", "2 GB", "4 GB", "8 GB", "16 GB", "32 GB", **each in one piece**, so at most `HDIOC_MAXSECTOR`: 1 GB on a 40 GB disk, 8 GB on 500 GB, 16 GB on 1 TB, 32 GB on 2 TB. It starts on 1 GB, or on the largest that fits when 1 GB doesn't. The picker's note: "412 GB of the hard disk is free." When more is free than the largest size, it goes on: " Loadout makes partitions of up to 8 GB on this hard disk: bigger ones are made of pieces, which some PS2 disk tools damage." When Task 2c's limit leaves out room past it, it goes on: " On this PS2, new partitions stay in the first 128 GB of the hard disk, the part Sony's HDD Browser can read." (Task 2c's words for the same cause win where they differ.)
- Buttons "_Make partition" / "Cancel". Kind Question; its yes is the confirmed flag.
- Busy: "Making the partition +FILES" / "Loadout Bay at 192.168.77.2 makes it and prepares it for files. Keep the PS2 on until it's done." No Cancel.
- Done: Ok "+FILES is on the hard disk" / "8 GB, ready for files. PS2 programs find it as hdd0:+FILES." Loadout connects again, and the new place is selected and opened.
- Failed: `-ENOSPC`: Error "There isn't room for an 8 GB partition" / "The hard disk's free space is in smaller pieces. Choose a smaller size." `-EEXIST`: Error "The hard disk has a partition named +FILES already" / "Nothing changed." Others: Error "+FILES wasn't made" / "<message> Nothing changed." (Loadout Bay removes a half-made partition.)

### Remove partition…

This design owns the partition rules and their texts; project 5's design follows them.

**What can't be removed** (Remove partition… disabled in the Hard disk menu and the row's right-click menu, its line beside it). The owner's never list (answer 2, with answer 5), and the standing rule that what the PS2 starts from stays as it is:

| Partition | Line | Judged by |
|---|---|---|
| `__system`, `__sysconf` | "The PS2 starts from these files, and changing them can stop it from starting." | Bay |
| `__net`, `__contents`, and any other `__` name | "The PS2's own system keeps its data here." | Bay |
| `__common` (answer 5) | "OPL and other programs keep settings in __common, so Loadout keeps it." | Bay |
| `__.POPS*` | "POPStarter keeps PS1 games here, and Loadout leaves them as they are." | Bay |
| `__linux.*` | not listed ("Another system lives here, and Loadout leaves it alone." from the Bay) | Bay |
| OPL's partition (`conf_hdd.cfg`'s) | "OPL keeps its apps, art, game settings and memory cards in this partition, so Loadout keeps it." | Bay |
| `PP.*` (games, HDD-OSD's apps) | games aren't listed; a `PP.*` partition with files: "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is." | Bay |
| A partition holding a driver a launcher loads | "A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it." | Bay |
| A partition holding a launcher's settings file | "A launcher reads its settings from this partition, so Loadout keeps it." | Bay |
| The partition Loadout Bay runs from (`bay=`) | "Loadout Bay runs from this partition, so Loadout keeps it." | Bay |
| Any partition on an APA-Jail disk | the APA-Jail line above | Bay |
| A partition whose loss leaves no way to start Loadout Bay (project 2's rule) | "Loadout Bay could no longer be started: keep +MEDIA, or add Loadout Bay to a start-up menu first." | Core |

Every other partition can be removed after the warning (answer 2): a leftover `+OPL2`, OPL's previous partition once OPL has moved (project 5), `+MEDIA`, another tool's, a half-made one. **A partition holding a file a launcher starts** can be removed too (answer 2: every other, and the ruling on projects 4 and 5); the warning names each menu item that stops working. It is never the last way to start Loadout Bay (the Core row above).

**The warning** (QuestionDialog, Kind Warn, Destructive, Cancel the default, ChooseItem):

- **Counting first**, with Busy "Counting what's in +OPL2" / "Loadout Bay at 192.168.77.2." and Cancel (`PATH_TREE` on the partition's root), so the numbers are true.
- Title: "Remove the partition +OPL2?"
- Body: "+OPL2 and everything in it leave the hard disk: 214 files in 18 folders, 1.2 GB, in a partition of 2 GB. This can't be undone on the PS2. Loadout Bay at 192.168.77.2 does it; keep the PS2 on until Loadout says it's done."
- Lines after it, only when they apply:
  - A file a launcher starts, one line per menu item (at most three, then "and 2 more"): "Free HDBoot's menu item wLaunchELF starts its program from +MEDIA, so it stops working."
  - OPL's previous partition (project 5's record names it): "OPL used +OPL until 27 Nov 2026. Once it's removed, OPL can't be switched back to it." Project 5 uses this line as it is.
- Choices (the first selected):
  - "Copy its files to this PC first, into Documents\PS2 Files\Deleted\2026-11-27\+OPL2 (1.2 GB, which can take a while)"
  - "Remove it without a copy"
- Buttons "_Remove partition" / "Cancel". The yes is the confirmed flag.
- **Cases**:
  - Empty: no choices; body "+OPL2 is empty. It leaves the hard disk, and its 2 GB become free space there."
  - Can't be opened: only "Remove it" as its choice; body "Loadout Bay can't open +DATA, so Loadout can't tell what it holds or copy it to this PC first. Another program may keep its files here; the PS2 may need them. It leaves the hard disk, and its 2 GB become free space there."
  - **Holding saves** (an OPL `VMC` folder, as OPL's previous partition has; novice answer 6): no choice, the copy always comes first; the body adds "Its VMC folder holds OPL's memory cards: the saves of 14 games. Loadout copies everything to this PC first."
  - Names left out, or a file of 4 GB or more: the first choice adds " (2 files Loadout can't copy stay behind and are lost)". The choice stays, as the owner offered the copy rather than requiring it. OPL's cards are always among what is copied: OPL names them within the rules, and they are far under 4 GB.
- **The copy first** is the Copy to this PC copy, into the Deleted folder. If any file fails, nothing is removed: Error "+OPL2 is still on the hard disk" / "Loadout couldn't copy APPS\x.elf to this PC: <message>. Nothing was removed."
- **Done**: Ok "+OPL2 is removed" / "The hard disk has room for a new partition of up to 2 GB. Its files are on this PC, in Documents\PS2 Files\Deleted\2026-11-27\+OPL2." (without a copy, the first sentence alone). The size is `PART_LIST`'s largest fitting size, read again after the removal. Loadout connects again, and the pane selects the next place.
- **Refused at the Bay** (the setup changed since the read): Error "Loadout Bay keeps +OPL2" / "<reason> Nothing changed."

## Progress, Cancel, and what a Cancel leaves

**Where it shows**: the page's status panel (Busy, with its progress bar), and Cancel in the page's command bar.

- The bar shows bytes of the whole batch. The detail reads "3 of 12 files · 1.1 of 3.4 MB · about 2 minutes left" (time left once a few seconds are measured). For the stick it adds " · the USB stick in the PS2 is slow". A copy of under a second shows no bar.
- **Headlines**: "Copying 12 items to APPS in +OPL"; "Copying 3 items to this PC"; "Copying to this PC before deleting"; "Deleting 3 items from wLaunchELF in +OPL" (no Cancel); "Renaming on memory card 1" with "The card copies the file to its new name. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; "Copying to memory card 1" with the same detail. The rail's activity line shows the same (above).
- **While it runs**: the Files tab's actions, places and folder changes are off, and the list stays visible; Connect again is off; the other tabs can be looked at, and their Save is off with "Wait for the copy to finish."; other pages work (Installed Games waits for the Bay, as today); closing Loadout asks as Install's close question does: "Stop the copy and close Loadout?"

**Cancel** stops between chunks, at once:

- To the PS2: the file being sent is left as it was on the PS2 (its `.part` goes, as `PATH_DELETE` takes the connection's own `.part`); files already sent stay. Warn "Copy stopped" / "5 of 12 files were copied to APPS in +OPL. The one being copied when you stopped, BOOT.ELF, is as it was."
- To this PC: the half-copied file is deleted on the PC; finished ones stay. Warn "Copy stopped" / "5 of 12 files are on this PC, in Documents\PS2 Files. The half-copied one was deleted."
- Before a delete or a partition removal: nothing is deleted, and the unfinished PC copy is deleted. Warn "Nothing was deleted" / "You stopped the copy to this PC before it finished. Everything is still on the PS2."
- **Done**: Ok "Copied 12 items to APPS in +OPL" / "2 replaced files are kept on the PS2 as .bak files." (only when true), or "Copied 12 items to APPS in +OPL" / "In about 4 minutes."

## Locks and refusals

- **The Bay's reason is shown as given**: after "Read only. " in the note line; as the disabled tooltips; after "Can't copy here: " while dragging; after "Not copied: <name> · " in the copy question.
- **Never reasons** as the guard words them, with this project's changes ("Loadout Bay", below): the system partitions' lines above; card boot folders "The PS2 can start from this memory card folder, and changing it can stop it from starting."; "FreeMcBoot needs this file to start the PS2."; "OSDMenu starts the PS2's menu from this file."; "PS2BBL loads this driver when the PS2 starts."; "This memory card starts the PS2 through this folder."; "OpenTuna starts this file from this memory card."; the stick's start files, made: "The PS2 would start from this file on a USB stick, so Loadout doesn't make it.", there already: "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is."; "A launcher loads this driver when the PS2 starts."; "Loadout Bay keeps itself here." / "Loadout Bay keeps itself in this folder."; "A launcher loads a driver inside this folder."; OPL's partition file: "OPL finds its partition through this file, so Loadout leaves it as it is." / "OPL finds its partition through a file inside this folder."
- **Loadout's own locks** (not the Bay's; a card's saves and owned folders, an APA-Jail disk's other partitions): "Saves are deleted on the Memory cards tab, which keeps a backup you can restore."; "OPL keeps its settings in this folder. The OPL's settings tab changes them."; "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first."; "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition." (the Bay refuses the last case too, whatever the PC sends).
- **Refusals show at the control**: every action that can't be taken is disabled with its reason as the tooltip, and in a menu with the reason under the item; nothing is refused only after a question.
- **Ask-first reasons** (they make the action's dialog a Warn; its yes is the confirmed flag): "A launcher reads its settings from this file."; "OPL keeps its settings in this file."; "A launcher starts this file."; "Loadout couldn't read the launcher's settings, so this file might start the PS2."; "Loadout asks before it changes a memory card."; "You start Loadout Bay from this file."; "Loadout Bay reads its network settings from this file."
- **A refusal Loadout didn't foresee** (the Bay answers `-EACCES` part-way): Error "Loadout Bay keeps this file as it is" / "<reason> 5 of 12 files were copied before it; the rest weren't." (with nothing done: "<reason> Nothing changed.").
- "Loadout can't change this place yet." never appears in this project (the Bay drops it).
- Never shown: Confirm/Never/Free, errno names, `mc0:`/`mass0:` paths, "PFS", "APA", "APA-Jail". Shown here, unlike other pages: names as they are on the PS2, `.bak` files, partition names, and `hdd0:+FILES` in Make partition's note.

## Keyboard and look

- Ctrl+6 opens PS2 Setup; Ctrl+Tab and Ctrl+Shift+Tab switch tabs. F5 is Connect again: it reads everything and comes back to the same folder if it is still there (else F12 in Appendix A).
- Places: Up and Down move and open; Tab goes on to the list.
- List: Enter opens a folder; Backspace and Alt+Up go up; Ctrl+A selects all; F2 is Rename…, Del is Delete…, Ctrl+Shift+N is New folder… (Explorer's keys); typing letters jumps to a name. After a delete the next item is selected; after a rename or a new folder, that item.
- Mouse: double-click opens a folder; drag from Explorer onto the list, a folder row or a place row; right-click menus.
- Tokens only: AppText; AppMuted for details, notes and the footer; AppLabel for PLACES and HARD DISK; AppAccent only for the drag-over line and the places pane's selection bar; AppWarn for refusals and left-out names; the status panel's own colours. No chips, no amber buttons in this tab. The lock is the only per-row decoration.
- Loadout runs as administrator (Windows blocks drops from Explorer): on the first refused drop, Warn "Windows doesn't let files be dropped into Loadout while it runs as administrator" / "Use Add from this PC, or start Loadout normally."
- Words: "memory card 1" and "memory card 2" in every sentence (the slots' own labels), "Memory card 1" as a row's name; "the USB stick in the PS2" wherever a stick on this PC could be meant too; "this PC" for the PC everywhere.

## Loadout Bay

Every item here is an executable change of Loadout Bay: host C tests, a new dev version, `docs/bay-protocol.md` in the same commit.

### The guard's changes

1. **The hard disk's other partitions open to files** (the advice's N10). `in_project_scope`'s "Loadout can't change this place yet." goes. A partition Loadout may change is every one but the Never partitions: `__mbr`, `__system` and `__sysconf` (their launcher settings files apart, as today), `__net`, `__contents`, `__linux.*`, `__.POPS*`, `PP.*`, and **every other `__` name but `__common`**, whose files may change (answer 5). Their Never and Confirm files stay as today. **On an APA-Jail disk** project 1's rule stays: changes only in OPL's partition, with the APA-Jail line as the reason elsewhere.
2. **OPL's partition file stays as it is.** `__common/OPL/conf_hdd.cfg` is Never for every path command, with "OPL finds its partition through this file, so Loadout leaves it as it is.", and the `OPL` folder that holds it can't be deleted or renamed ("OPL finds its partition through a file inside this folder."). Without this, change 1 would make it Free, and deleting or replacing it would send OPL to another partition without a word. Project 5 changes it through its own move command, which judges it itself.
3. **Loadout Bay's own file** (the advice's N9): the file in `bay=` and `loadout-bay.cfg` beside it are Confirm for a replace, a delete and a rename wherever they are (stick, card, `__common`, another partition), with "You start Loadout Bay from this file." and "Loadout Bay reads its network settings from this file." A delete keeps them as `.bak`, as for every Confirm file. In OPL's partition, Loadout Bay's folder stays Never.
4. **Reasons** (the advice's N11, and one of mine): `PP.*` reads "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is."; `__.POPS*` gets its own "POPStarter keeps PS1 games here, and Loadout leaves them as they are." (`__linux.*` keeps "Another system lives here, and Loadout leaves it alone."); "Free McBoot needs this file to start the PS2." becomes "FreeMcBoot needs this file to start the PS2."; the stick's start files keep "…so Loadout doesn't make it." for a write and get "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is." for a delete or rename of one that is there. Pages that show these texts (Apps, PS2 Setup's tabs) follow in the same commit.
5. **Partitions**: `guard_classify_partition` (name to be the builder's) judges making and removing, by the rules in "Make partition…" and "Remove partition…" that say "Bay". It is a pure function over the setup and the partition list, so host tests cover it.
6. **Multi-install cards** follow project 3's change (its answer 7); this project adds nothing there. Task 2c's launcher coverage (FunTuna's menu, Free HDBoot's and PS2BBL 1.2.0's other settings files, `BOOT.ELF` on a card with a system-update folder) shows here as more locks and ask-first files, with no work of its own.
7. **A stick swapped since the setup**: Loadout Bay notes the stick it found at the connection's start (by what identifies it: the volume serial if the FAT driver gives it, else its size and its root's listing) and refuses any change on a stick that isn't that one with `-ESTALE`, as it does for a card swapped since. Loadout tells it as F8 ("The USB stick in the PS2 changed since Loadout read it" / "Loadout read it again and changed nothing. Check the files and try again.") and reads again.

### Every name usable (the advice's N1)

The advice's preferred fix, not only its minimum: Loadout Bay lists, reads, renames away and deletes every name a device holds, and still makes only names inside today's rules. **It is built first**, with `PATH_TREE`, in the shared Bay foundation task at the start of project 3's plan, as Memory cards' backups need every name too; this project builds on it.

**The wire form.** A path may carry any byte of an existing name as `%XX` (two hex digits). Loadout Bay sends every byte outside letters, digits, space and `_ . - + ( )` that way, `%` itself included. No path inside today's rules holds a `%`, so every path that works today means the same.

**Existing names** (in `PATH_BROWSE`, `PATH_TREE`, `PATH_CLASS`, `PATH_CLASSES`, `PATH_READ`, `PATH_DELETE`, `PATH_RENAME`'s old path, and the folders above the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path): a segment decodes to 1 to 255 bytes (31 on a card), with no NUL and no `/`, not `.` or `..`, never ending in `.` or a space. On a card or the stick it also holds none of `? * : " < > | \` and no byte below 0x20, which those drivers read as patterns or refuse. The whole path, escaped, is at most 255 bytes.

**Names Loadout Bay makes** keep today's rules: the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path takes no `%`, and partitions are made with the names in "Make partition…".

**Judging.** The guard judges an existing name as `paths_walk_class` already judges an odd name inside a folder: each byte it can't take stands as `_`. On the stick it is also judged with each such character (a UTF-8 sequence, or a byte that isn't one) standing for any one character, and the stricter class wins, so a name the stick's driver could take for a protected one (FatFs folds case for long names) is judged as that one. Every protected name keeps to today's characters, so on PFS and cards, which compare bytes, an odd name can't match one.

**The exact entry.** Before it reads, deletes or renames through a path whose last segment is escaped, Loadout Bay finds the entry in its folder's listing whose name is those bytes exactly; with none, `-ENOENT`. So a driver that folds case or characters can't take the command to another entry.

**Left out**, and counted in `PATH_BROWSE` and `PATH_TREE`: names that break the rules for existing names, and paths too long once escaped. Rare: a FAT name the stick's driver gives with `?` for a character its code page lacks, a PFS name ending in a space, a deep path of non-Latin names.

**Why the guard's reasons allow it.** The rules exist so the guard can match protected names, and so Loadout Bay never makes a name a driver would change (FAT drops a trailing dot or space: `RESCUE.ELF.` would make `RESCUE.ELF`). Loadout Bay still makes no odd name, and a trailing dot or space stays refused for existing names too. A folder delete already removes odd names inside it today, judged with `_`; the fix gives a top-level path the same judgement and adds two stricter checks (the stick's folded form, the exact entry). A launcher's setting that names an odd path already makes the setup unparsed, so a program a launcher starts by such a name still asks first. Nothing the guard keeps becomes reachable.

**`PATH_LIST` stays as it is**, for the Apps page and PS2 Setup's other tabs. The PC decodes a name's bytes as UTF-8 when they are valid UTF-8, else as Latin-1, and keeps the escaped form to send back.

### New commands (still protocol 8)

Numbers: the next free ones when each is built (`PATH_TREE` in the shared foundation task, the rest in this project's plan; projects 3 and 5 add commands too; one list in `bay-protocol.md`). Every one gets `-EBUSY` while an install is open, `-ENODEV` without its device, and is answered `-ENOSYS` by an older Loadout Bay. Exact layouts and page sizes are the builder's, within the reply buffer; the fields are these.

- **`PATH_BROWSE`** (path of a folder, first entry): the listing the tab shows. Header: total, count, names left out, the class a new file or folder made here would get with its reason (the advice's N3), a table of the distinct reasons in this reply. Each entry: the escaped name, folder or file, size (`0xFFFFFFFF` from 4 GiB), date (as `PATH_LIST`), the class a change to it would get (the strictest of replacing, deleting and renaming it, by the guard's lists; a folder's contents aren't walked), whether a delete keeps it as `.bak` (Confirm by itself), and its reason's index (the advice's N2).
- **`PATH_CLASSES`** (a folder, then up to a request's worth of paths under it, escaped, NUL-separated): the class a write of each would get, with reason indexes and a reason table. One request settles a copy's items before anything is sent.
- **`PATH_TREE`** (a path, a "go on" flag): under it, the files, folders and bytes (64-bit), the names left out, the files of 4 GiB or more with the first one's path, and the strictest class a delete gets with its reason (`paths_walk_classify`). It replies after about a second with what it has counted and whether it is done; the next `PATH_TREE` of the same path with "go on" continues the same walk (the walk already keeps its place by depth and index); any other command ends it. So Loadout shows a count and Cancel stops it.
- **`PLACE_SPACE`** (a place's root: `mass0:/`, `mc0:/`, `mc1:/`, `hdd0:<partition>`): total bytes, free bytes, the unit room is counted in (a PFS zone, a card's 1 KiB cluster, the stick's cluster), and a flag for a partition PFS can't mount ("Can't be opened"). Cards: from `mcGetInfo` (if project 3's card command gives this, Loadout uses that and the Bay may answer cards from the same code). Partitions: `files_partition_space` and `partition_bytes`. The stick: the FAT driver's new call (below).
- **`PART_LIST`**: key=value lines, as `CONSOLE_INFO`. The disk: total sectors, `FREE_SPACE`'s free sectors, the unused sectors (gaps and after the list's end), the largest single piece (`HDIOC_MAXSECTOR`), the sizes that fit now (each of the nine, in one piece: an `__empty` gap at least that big, or `roundup(end, S) + S` within the disk when the list ends on 128 MB, with the list's end from the fixed `partition_list_end`; on an APA-Jail disk none; none that would end past Task 2c's limit), APA-Jail, the limit (`CONSOLE_INFO`'s `apa_limit`, from Task 2c's limit function: the APA-Jail area's end, or 268,435,456 sectors with an original HDD-OSD's or PSBBN's marks unless a known 48-bit copy, failing closed when `__system` can't be read), and the number of game partitions. Then one line per main partition that isn't a game or `__empty`, in disk order: its escaped name, its kind (files, other), its size with its pieces, its number of pieces, whether it may be changed, and whether it may be removed with the Bay's line when not.
- **`PART_MAKE`** (name, size, flags with the confirmed bit): refused without the confirmed bit (`-ECANCELED`, "Loadout asks before it changes the hard disk's partitions."), on an APA-Jail disk (`-EACCES` with the line), for a name outside letters, digits and `+ _ . -`, over 32 bytes, starting with `__` or `PP.` in any case, or ending in a dot (`-EINVAL`), for a name taken in any case (`-EEXIST`), for a size that doesn't fit in one piece by `PART_LIST`'s rule, or one that would end past Task 2c's limit (`-EFBIG`, as a game's install answers it). Then it creates the partition in one piece, checks where the driver put it against the same limit (and removes it again, `-EFBIG`, if it ends past it), and formats it with OPL's arguments. A format that fails removes the partition again and answers the error. `PART_LIST` and `PART_MAKE` share one fit function, which project 5's move reuses.
- **`PART_REMOVE`** (name, flags with the confirmed bit): refused without the confirmed bit (`-ECANCELED`), for the never list and the other "Bay" rows of the table above (`-EACCES` with the line), and for a game partition (`-EACCES`, "Games are removed on Installed Games."). It unmounts the partition if it is mounted, removes it with its pieces, and forgets the connection's setup, so the next path command finds it again.

### The existing PATH commands

- They take escaped existing names as above. A path with `%` sent to an older Loadout Bay gets `-EINVAL`, but Loadout only sends one it learnt from `PATH_BROWSE`, so it knows the Bay is new.
- Their limits stay: names made at most 59 bytes (26 on a card), whole paths 255 bytes, 32-bit sizes and offsets.

### The stick's free space

The ruling: vendor the FAT driver only if no existing call gives the stick's free space.

1. **First the builder checks** the FAT driver of the ps2sdk Loadout Bay is built with (the pinned image's) for any devctl or ioctl that gives free space. ps2sdk master has none (Facts); if the pinned one has one, Loadout Bay uses it and nothing is vendored.
2. **Without one, Loadout Bay vendors the driver**, as it does the APA driver: `ps2/third_party/ps2sdk-bdmfs-fatfs`, from the same ps2sdk commit as the APA driver, with FatFs at the commit ps2sdk's `external_deps` pins, unchanged apart from one devctl marked `Loadout:` that gives a volume's free and total clusters and the cluster size (FatFs's `f_getfree`). Everything else on the stick works as before. Its README lists the change, as `ps2sdk-apa`'s does. Offering the devctl to ps2sdk as a pull request, as #979 was, is the owner's call.
3. **If neither is done**, the stick has no room check: its row shows no free space, the copy question skips the room sentence for it, and a full stick is the clean `-ENOSPC` of F17 (the `.part` deleted, the file being sent as it was, the files before it whole).

### Mounting

ps2fs mounts one partition at a time. The page's read mounts each partition Loadout may change in turn for `PLACE_SPACE` (read-only; Never partitions aren't mounted for it), and browsing between partitions remounts. The builder measures the read in PCSX2 (seven partitions) and on the owner's console (read only). Over 2 seconds, ps2fs gets `-m 2`, the change project 5 needs anyway, if the IOP's memory allows it (measured first in PCSX2); if it doesn't, one mount at a time stays, as the ruling for project 5 has it.

### Host C tests (`make -C ps2 test`)

They fail first, then pass:

- **Escapes**: parse and decode (`%5B`, `%c3%a9`, `%25`); refused: a bad hex digit, `%00`, `%2F`, a decoded trailing `.` or space, `? * : " < > | \` and bytes below 0x20 on a card or the stick (allowed on PFS), a card name over 31 bytes, an escaped path over 255 bytes; names made with `%` refused for write, commit, mkdir and rename's new name, allowed in their folders.
- **Judging**: `mass0:/RE%C5%BFCUE.ELF` and `mass0:/r%C3%A9scue.elf` both judged as the stick's `RESCUE.ELF` by the folded form (the second only to be safe), while `mass0:/APPS/Pok%C3%A9mon` stays Free; `mc0:/BAEXEC-SYSTEM/osd%5B1%5D.elf` Never; an odd `.ELF` Confirm with `config_unparsed`; an odd name in OPL's partition outside an app's folder takes the delete rule; the exact-entry check against the fake file system (a folder holding `Pokémon` but not `POKÉMON` gives `-ENOENT` for the second).
- **`PATH_BROWSE`**: entries with classes, keep-as-`.bak` bits and reason indexes for a Never file, a launch target, OPL's settings, the Bay's own file (N9), a card's save; the new-entry class of the stick's root, a card's top, the Bay's folder, `__system`; left-out counts; paging.
- **`PATH_CLASSES`** and **`PATH_TREE`**: totals on the fake file system with nested folders, an odd name, a 4 GiB file, a Never file deep inside; pausing and going on gives the same totals as one walk; another command ends it.
- **The guard's changes**: other partitions Free, `__common`'s files Free, an unknown `__name` Never, `__common/OPL/conf_hdd.cfg` and its folder Never for write, delete and rename (also when OPL's partition is `__common`), N9 Confirm on the stick, a card and `__common`, the new reasons; on an APA-Jail disk every partition but OPL's refused; a change on a swapped stick `-ESTALE`.
- **Partitions**: the fit function over lists: gaps, an end on and off 128 MB, an empty-named partition before the end (the fixed `partition_list_end`), `HDIOC_MAXSECTOR`, padding to a piece's own size, APA-Jail, Task 2c's limit (its own tests are Task 2c's; here, that the fit function and the post-make check use it); the make rules (each name rule, any-case taken name); the remove rules (each row of the table, a game, a partition with a launch target allowed, with a driver or a settings file refused, the `bay=` partition refused).

**The power-cut matrix**, on the PC with the partition-move study's tools (`Documents\Loadout-Research\opl-partition-grow\work\`: ps2sdk's APA, PFS and fsck built for the PC, `atad_crash.c`, `apacheck.py`), run on `PART_MAKE`'s exact sequence (create, then format) and on `PART_REMOVE`, with the vendored driver: every cut point leaves nothing changed, an unformatted partition (listed "Can't be opened", removable), or the whole result; never a broken partition chain.

## Tests

- **.NET, against FakeLoadoutBay**, which gets the new commands with the same rules (escapes, classes, trees, space, partitions). Tests that fail first, for:
  - Names from this PC: each rule of answer 7 (`[`, `{`, é, `&`, a trailing dot, 60 bytes, a card's 26 and 31, " (2)" against the PS2 and within one copy, a path over 255 bytes); Windows names from the PS2 (`AUX`, case twins on a card).
  - The copy plan: room on each kind of place (zones, clusters, `.bak` room, an older `.bak` given back), the one question's sentences, items, picker and Kind in each mix, the confirmed flag only on "Asks first" items or a card's, no question when nothing needs one.
  - Copies both ways: chunks, the PC's `.part` and size check, Cancel's three results, a lost connection, `-ENOSPC` part-way, `-EROFS`, an unforeseen `-EACCES`.
  - Delete: the table's six cells at 1 GB and around it, `VMC` and a `.bin` in it (on the hard disk and the stick) never offered without a copy, OPL's folders named by what OPL loses, the copy before, nothing deleted when the copy fails or is cancelled, the Deleted folder's day/place/path and " (2)", the Confirm item kept as `.bak`, the last way to Loadout Bay refused, Restore putting the items back.
  - Replace: the old file's dated copy in `Replaced` before the new one is sent, the over-1-GB picker, saves always copied; Restore previous version… with the `.bak` and dated copies, itself keeping a copy.
  - A write cut short: an open record with the name missing or short gives the Warn and Restore previous version; a whole name closes the record silently; a leftover `.part` lists as "Unfinished copy".
  - A card's saves and owned folders: copy to this PC works; Rename, Delete, Add and New folder off with their tooltips, inside them too; a card's other files work behind the card's Confirm.
  - OPL's partition: Loadout Bay's update room not counted as free, and the doesn't-fit status with "Change OPL's partition size…".
  - Rename and New folder: check notes, any-case taken, the card's copy body, an odd name starting with its fitted form.
  - Partitions: the places pane's rows and order from `PART_LIST` (OPL's, its previous one, `__common`, the rest by name; the folded read-only row; "Can't be opened"; games counted), APA-Jail's read-only partitions, the Hard disk menu's items and reasons, Make's notes and sizes (one piece, the default, the notes when more is free and when Task 2c's limit cuts it), Remove's table (each row's line, launch-target lines with the menu's item names, the previous partition's line, a `VMC` partition copied always), the done texts with the measured size, connecting again after each.
  - The rail's activity line for copies, deletes and partition changes.
  - States and texts (Appendix A), and ReadmeTests for the README's new labels.
- **PCSX2, the GUI**, with the disk as in the earlier checks (40 GB, 14 games, the owner's `FREEHDB.CNF` in `__sysconf/FMCB`), plus a stick image written by Windows (PCSX2 USB via `pcsx2-usb.ps1`) holding `PS2BBL[05-10-2023]`, `Pokémon` and `Tom & Jerry`, and both card images. PCSX2 locks its files, so images are made and read with PCSX2 closed (`pcsx2-close.ps1`), then it is started again. Unique names so one round settles each check (such as `Loadout files 27`). Checks:
  - Browse every place; copy a folder to this PC and back; drag from Explorer onto the list, a folder row and a place row; replace a file and see its `.bak`; the copy question with renamed, ask-first and refused items.
  - Odd names: list `PS2BBL[05-10-2023]` on the stick, copy it to this PC, rename it, delete it with its PC copy in `Deleted\…\USB stick\…`, and Restore it.
  - Delete over 1 GB without a copy; `VMC` in `+OPL` offered only with a copy; a card write with its Warn; a card's save copy-only, with the link to Memory cards; a FreeMcBoot card's locks.
  - A write cut short: close PCSX2 while a file on the stick image is replaced, then Connect and Restore previous version from the Warn.
  - Make `+LOADOUT27` (1 GB, the largest on this disk), then start wLaunchELF in PCSX2 and see `hdd0:+LOADOUT27` open and take a file; remove it with and without the copy; close PCSX2 while a partition is made, then see the next Connect list nothing new or "Can't be opened", and remove it.
  - Each refusal: the system partitions, `__common`, OPL's partition, `conf_hdd.cfg`, the Bay's own partition and file.
  - Screenshots go to an independent UX agent, as the owner's rule asks.
- **The owner's console only with the owner's OK.** First a read-only round: Connect, open each place, copy one folder to this PC, measure the page's read (mounting). Then, with OK: a file copied into the stick's `Loadout-room-test` folder and deleted again by name; a 128 MB test partition made and removed. **Memory card writes there wait until the owner is at the console, on Tuesday 2026-12-01 or later**, as part 1 says.

## README and CHANGELOG

- **README**: a paragraph "Files on the PS2" in the PS2 Setup part: the places (the stick in the PS2, the hard disk's partitions, both memory cards); browse, copy both ways with drag and drop, rename, delete, new folder; a replace keeps the old file on the PS2 and a copy on this PC; a delete copies to `Documents\PS2 Files\Deleted` first (changeable in Settings), and over 1 GB can go without a copy unless it holds saves; Restore and Restore previous version…; a memory card's saves are copied to this PC here and changed on Memory cards; names the PS2 can't take are changed and shown first; copies to the stick in the PS2 are slow; Make partition… and Remove partition… under Hard disk, which partitions stay, nothing made or removed on a disk PSBBN shares with a PC (files there change only in OPL's partition); files the PS2 starts from are read only. `docs/bay-protocol.md` gets the escapes, the new commands and the guard's changes.
- **THIRD-PARTY-NOTICES.txt** (shown on the About page): the vendored FAT driver (AFL-2.0) and FatFs (its own licence), with where they come from; `ps2/third_party/README.md` too.
- **CHANGELOG**: the 0.12.0 entry. ReadmeTests guard the new labels. Version `0.12.0-dev.N` per executable change.

## Left to the builder

- Command numbers, payload layouts and page sizes within the reply buffer; `PATH_TREE`'s time budget; status codes where none is named.
- Names and places in code: Core types for places, entries, the copy plan, name fitting, delete and partition flows; the tab's view model; FakeLoadoutBay's new commands.
- Which bytes the stick's FAT driver gives for a long name (UTF-8 or a code page, FatFs's `FF_LFN_UNICODE`), measured in PCSX2 with the Windows-written stick; the display of a card name that isn't UTF-8 (Latin-1, or Shift-JIS on cards if it reads better).
- How long `f_getfree` takes on a big FAT32 stick at its first call (it may scan the FAT); if seconds, it runs once per read with the place's row showing "Reading…".
- The card's total size for "free of 7.8 MB" (project 3's card command, or a fixed 8 MB card's size when the driver has none).
- The PFS room margin for folders and file entries, measured, so a copy that passes the check fits.
- The page's read time with one mount, and `-m 2` if over 2 seconds.
- Deleting a big folder in one `PATH_DELETE`: measured in PCSX2 with 2,000 files; if it passes the PC's reply timeout, the PC waits longer for that command.
- The time-left estimate's start (after how many seconds) and its smoothing.
- How Remove's warning gets the menu items' names (PS2 Setup's read of the launchers' files, `CONSOLE_INFO`'s `launch_by`).
- What the PS2's browser shows for a folder without `icon.sys` at a card's top (New folder's note).
- The Recycle Bin check for Copy to this PC's question; the administrator check for drops.
- SpeedTest: `<ip> path browse|tree|classes <path>`, `<ip> place space <path>`, `<ip> part list|make|remove` (with `--confirmed`), so console checks need no TV.
- Texts for cases the advice didn't word, in Loadout's tone, for the UX agent's review.
- What identifies a stick for `-ESTALE` (the volume serial through the FAT driver, or its size and root listing).
- The record of a running change (`data\loadout.sqlite`, beside project 3's card jobs), and what "whole" means for it (the size sent).
- Whether "Restore" after a delete stays available after Connect again (the Deleted copy is still there), or only until the next action as designed.

## Calls I made

Each one line, for the owner to check:

1. Answers vs UX advice: a partition holding a file a launcher starts can be removed after a warning naming each menu item (answer 2: every other), not refused as the advice had it.
2. Still refused beyond the owner's list, by the never-brick rule: partitions holding a driver a launcher loads or a launcher's settings file, and the one Loadout Bay runs from.
3. Project 2's rule (only the last way to start Loadout Bay is refused) applies to Files' deletes, renames and partition removals too.
4. Every `__` name but `__common` is read only and can't be removed, not only the owner's named ones.
5. A place shown Read only is never removed: `PP.*` partitions with files too; games stay on Installed Games.
6. `__common/OPL/conf_hdd.cfg` and its folder become Never for path commands, as opening `__common` (answer 5) would otherwise make them Free; project 5 changes the file through its own command.
7. Make partition offers sizes in one piece only (up to 1 GB on a 40 GB disk, 8 GB on 500 GB), not the advice's sizes up to 32 GB made of pieces, as ps2sdk's disk check damages those until PR #976 lands. Cost: no big partition on a small disk. (Accepted at the builder check.)
8. No new partition ends past Task 2c's limit (the owner's "Fence installs, in 0.12.0"), checked before and after making; this design only uses the limit function, whose rules are Task 2c's.
9. Make and Remove need the confirmed flag (the dialog's yes), so no client makes or removes a partition without one.
10. Copies before a delete go in day folders, `Deleted\2026-11-27\…`, as answer 8 shows, not the advice's day and time; an item already there that day gets " (2)".
11. Over 1 GB, when the copy can't be whole, only "Delete without a copy" is offered with the reason; at 1 GB or less, Delete is off then.
12. "1 GB" is the whole selection's bytes from the Bay's count, in the GB Loadout shows.
13. The N1 fix is the advice's preferred one: escaped names (`%XX`) for listing, reading, renaming away and deleting; Loadout Bay never makes such a name. (Accepted at the builder check; built in the shared foundation task.)
14. Odd names are judged with `_`, on the stick also with each odd character as any character, and must match an entry byte for byte. (Accepted with 13.)
15. Names still left out after the fix are counted, and the advice's rules for them stay.
16. `PATH_LIST` stays as it is; the tab uses a new `PATH_BROWSE` with classes, reasons and the left-out count.
17. The copy question learns every item's class with one `PATH_CLASSES` request rather than a `PATH_CLASS` per item.
18. The stick's free space comes from an existing driver call if the pinned ps2sdk has one, else from a vendored FAT driver with one added call; without either, no room check on the stick and a clean `-ENOSPC` (the builder-check ruling).
19. Remove's done line gives the largest new partition measured after the removal, not "its 2 GB are free for new partitions", as APA merges free space in pieces of at most 1 GiB.
20. The HARD DISK heading shows `FREE_SPACE`'s number, as Installed Games does; Make offers only sizes that really fit.
21. Multi-install cards follow project 3's guard change (ordinary saves are files like any other), not the advice's whole-card lock.
22. N9's reasons: "You start Loadout Bay from this file." and "Loadout Bay reads its network settings from this file."
23. The stick's start files get a second reason for one that is there: "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is."
24. Remove's warning names the partition OPL moved from, using what project 5 records, in this design's words ("OPL used +OPL until 27 Nov 2026. Once it's removed, OPL can't be switched back to it."), which project 5 uses.
25. Rename of a name Loadout Bay couldn't make starts with its fitted form, which is how such names are put right.
26. After a partition is made or removed, Loadout connects again, so Loadout Bay's setup is fresh; `PART_REMOVE` also forgets it.
27. Copies to this PC are checked by size against the Bay's listing, not by a second read.
28. Partition lists leave games out (counted only), so a disk with hundreds of games fits the reply.
29. Dates on the stick stay empty (N14 left out).
30. New SpeedTest commands for browse, tree, space and partitions, so console checks need no TV (part 1 added none).
31. The copy-to-PC folder used last is kept in Loadout's settings; the one Settings row is "Files backups", in Backups (below, 35).
32. A card's saves, its `OPL` folder and a launcher's folders are copy-to-PC only here, with project 3's tooltips, by one Core rule both tabs share (novice answer 5 with the review's item 4); a card's other files work as anywhere else.
33. "Holding saves" (no "Delete without a copy", novice answer 6) means OPL's `VMC` folder in OPL's partition, its previous partition or at the stick's root, a `.bin` in it, or a folder holding one; a partition holding one is always copied before it is removed.
34. The rule "every write that keeps a `.bak` also keeps a dated copy on this PC" covers Files' replaces and Restores: the old file goes to `Documents\PS2 Files\Replaced\<day>\<place>\<path>` first; over 1 GB of old files without saves the question offers to skip that copy (see Open for the owner).
35. The Settings row is "Files backups" and holds `Documents\PS2 Files` (with `Deleted` and `Replaced` in it), beside project 3's saves row, rather than a row for `Deleted` alone; changing it still moves where pre-delete copies go (answer 8).
36. "Restore" after a delete puts the items back through Add from this PC's flow; "Restore previous version…" on a file picks the PS2's `.bak` or a dated copy from this PC (novice answer 9; the review's item 9).
37. A replace cut short (any device, not only cards) is recovered at the next Connect from a record of the running change: a Warn with "Restore previous version"; a card write is never called whole or nothing.
38. Places order (the builder-check ruling): OPL's partition, OPL's previous partition (detail "OPL's backup · 128 MB", from the review), `__common`, the rest by name; the read-only partitions fold into one row (the review's clutter list).
39. Partition actions are in a "Hard disk ▾" menu button on the HARD DISK heading and on a partition's right-click menu (novice answer 10), with each disabled item's reason beside it.
40. On an APA-Jail disk, files change only in OPL's partition (project 1's rule, the builder-check ruling); the other partitions browse and copy to this PC, read only.
41. In OPL's partition, the room for Loadout Bay's next update isn't counted as free (the builder-check ruling), and the doesn't-fit status carries "Change OPL's partition size…" (novice answer 7).
42. Each change runs on a fresh connection, and Loadout Bay refuses a change on a stick swapped since its setup with `-ESTALE`, as for cards (the builder-check ruling).
43. The stick's slow note is cut from the note line; its tooltip, the copy question and the progress line keep it (the review's clutter list).
44. Toolbar and menus say "this PC" ("Copy to this PC…", "Add from this PC ▾"), and sentences say "memory card 1", with "Leave the card in the PS2, and the PS2 on, until Loadout says it's done." for every card write (the review's consistency list).
45. The rail's activity line shows Files' copies, deletes and partition changes, as project 3's card jobs do (the review's item 10).
46. Delete's question in OPL's partition names what OPL loses with each of its folders (the review's item 5), and the can't-be-opened removal adds "Another program may keep its files here; the PS2 may need them."
47. A leftover `.part` lists muted as "Unfinished copy" (the review's P4 list).
48. The escapes and `PATH_TREE` move into the shared Bay foundation task at the start of project 3's plan, and the `partition_list_end` fix with them (the planning order).

## Appendix A: states

Each status is a headline / detail pair. Empty states are an EmptyState card with a headline, a detail and buttons.

| # | State | What shows |
|---|---|---|
| F1 | Not connected, Bay busy reading or installing | The page's P1, P2, P8, P9. Under P8 inside the tab: Warn "Loadout Bay is installing a game" / "Files can be copied when it's done." Actions off; browsing works only if the Bay answers. |
| F2 | Loadout Bay without the Files commands | Card "Update Loadout Bay to see the PS2's files" / "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its files." [Update Loadout Bay] |
| F3 | Page read, Files shown | The places, the opened place's list |
| F4 | Reading a folder | "Reading the folder…" after 300 ms; quick reads show no text |
| F5 | Empty folder | The list's empty texts |
| F6 | No USB stick | Selecting it shows a card: "No USB stick is in the PS2" / "Plug one into a USB port on the front of the PS2, then Connect again." [Connect again] |
| F7 | No card in a slot | Card: "No PS2 memory card in slot 1" / "Loadout Bay finds no formatted PS2 memory card there. Put one in, then Connect again." [Connect again] |
| F8 | Stick or card taken out or swapped since the read (`-ENODEV`, `-ESTALE`) | Taken out: Error "The USB stick isn't in the PS2 any more" (or "Memory card 1 isn't in the PS2 any more") / "Put it back, then Connect again." The place turns to F6 or F7 at the next read. Swapped: Warn "The USB stick in the PS2 changed since Loadout read it" (or "Memory card 1 changed…") / "Loadout read it again and changed nothing. Check the files and try again." |
| F9 | Locked place or folder | Note 1, write buttons off with the reason |
| F10 | Card open | Notes 3 to 5; a save and the owned folders copy-to-PC only |
| F11 | USB stick open | Changed column empty; the slow note in its tooltip, the copy question and the progress line |
| F12 | Folder gone since it was listed | Warn "That folder isn't on the PS2 any more" / "Loadout opened the nearest folder that is." |
| F13 | Names left out | Note 2, Delete's rules |
| F14 | Copying (either way), counting, deleting, renaming on a card | "Progress, Cancel" |
| F15 | Cancelled | "Progress, Cancel" |
| F16 | No room (PS2 or PC) | Before anything is sent, as in Copy to this PC and Add from this PC; in OPL's partition with "Change OPL's partition size…" |
| F17 | Full part-way (another program filled it meanwhile) | Error "There isn't room on the USB stick" / "5 of 12 files were copied; the rest weren't. The one being copied is as it was." |
| F18 | Stick write-protected (`-EROFS`) | Error "The USB stick in the PS2 is write-protected" / "Nothing was copied. Slide its lock off, then Connect again." |
| F19 | Connection lost | Error "The copy stopped: the connection to Loadout Bay was lost" / "5 of 12 files were copied. The one being copied, BOOT.ELF, is as it was on the PS2. Connect again to see what's there." (for a delete: "Some items may be deleted. Their copy is on this PC, in Documents\PS2 Files\Deleted\2026-11-27\…. Connect again to see what's there.") |
| F20 | A PS2 read failed (`-EIO`) | Error "Loadout Bay couldn't read BOOT.ELF" / "The hard disk gave an error at this file. The other files were copied." (before a delete or removal: nothing is deleted) |
| F21 | Other Bay errors | Error "Loadout Bay couldn't copy BOOT.ELF" / "<message> 5 of 12 files were copied." |
| F22 | APA-Jail disk | Make and Remove off, with the APA-Jail line; files change only in OPL's partition, the others read only with the APA-Jail files line |
| F23 | No hard disk | No HARD DISK group |
| F24 | No size fits | Make off: "The hard disk has no room for a new partition." (with Task 2c's limit as the cause: "The hard disk has no room for a new partition in its first 128 GB, the part Sony's HDD Browser can read.") |
| F25 | Make failed | As in "Make partition…" |
| F26 | A half-made partition (power cut) | Listed "Can't be opened"; Remove partition… works for it |
| F27 | Remove refused at the Bay | Error "Loadout Bay keeps +OPL2" / "<reason> Nothing changed." |
| F28 | Drop not taken | The footer lines in Add from this PC |
| F29 | Loadout runs as administrator | Warn "Windows doesn't let files be dropped into Loadout while it runs as administrator" / "Use Add from this PC, or start Loadout normally." |
| F30 | A write cut short, found at Connect | Warn "BOOT.ELF on memory card 1 wasn't written whole" / "The PS2 went off or the card came out while Loadout Bay wrote it. Its previous version is still there." [Restore previous version] (on the stick: "…or the USB stick came out…"; on the hard disk: "The PS2 went off or the connection was lost while Loadout Bay wrote it…") |
| F31 | Restored | Ok "Restored 3 items to wLaunchELF in +OPL" / "From their copy on this PC, which stays there."; Ok "BOOT.ELF is restored" / "The version of 20 Nov 2026. The one it replaced is kept." |

## Open for the owner

**Settled at the owner's approval (2026-11-27):** (1) keep the choice: over 1 GB and holding no saves, "Replace them" without a PC copy is offered beside the copy-first default (the same rule as novice answer 6 for deletes); (2) "Copy PS2 path", (3) "Add to the start-up menu…" and (4) "Show in Files" are added as right-click items, one step away.

What the review proposes that the owner's answers don't settle and that is more than wording, and one cost of the cross-doc rule. None is applied beyond what the text says.

1. **Replacing more than 1 GB of old files**: the rule "every write that keeps a `.bak` also keeps a dated copy on this PC" means a big replace first reads the old files from the PS2 (about 1 MB/s on the stick). I offer, over 1 GB and without saves, "Replace them (the PS2 keeps each old one as .bak, and this PC no copy)" beside the copy-first default. Keep that choice, or always copy?
2. **"Copy PS2 path"** in the list's right-click menu (the review's power-user list): the path as launchers and wLaunchELF write it (`hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF`, `mc0:/BOOT/BOOT.ELF`, `mass:/APPS/…`). Cheap. Add it?
3. **"Add to the start-up menu…"** on an `.ELF`'s right-click menu, opening project 2's Add item… with that file (and project 2's "Another file on the PS2…" in its picker, built on `PATH_BROWSE`). It joins projects 2 and 4. Add it?
4. **"Show in Files"** from project 2's settings file row and menu headings, and from project 3's save details, opening this tab at that file (so a power user can copy a file to this PC, edit it, and copy it back, with Files' questions and `.bak`). Add it?
