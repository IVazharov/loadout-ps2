# Changing OPL's partition size: moving OPL to a new partition

Date: 2026-11-27. Status: approved by the owner on 2026-11-27, updated the same day after a builder check and a novice-persona UX review. Goes into 0.12.0, after projects 2 to 4.

This is project 5 of console control. It builds on three designs and repeats none of them:

- project 1's approved design, `docs/superpowers/specs/2026-11-26-console-control-design.md`: Loadout Bay's path commands, its never-brick guard, Confirm writes that keep the old file as `.bak`, and how Loadout Bay starts a new copy of itself from memory (`ELF_RUN`) and saves it over the file it was started from (`ELF_SAVE`, over `argv[0]`);
- project 2's, `2026-11-27-ps2-setup-design.md`: the Start-up menu tab, whose menu reading and writing this move uses to point menu items at the new partition;
- project 4's, `2026-11-27-ps2-files-design.md`: the Files tab, `PATH_TREE`, and Loadout Bay's partition list, make and remove (`PART_LIST`, `PART_MAKE`, `PART_REMOVE` and their shared fit function), which the move uses inside Loadout Bay. **The Files design owns the partition rules and their texts** (the controller's ruling); where the two differ, it wins.

The owner's answers of 2026-11-27 (`.superpowers/sdd/2026-11-26-console-control-part-1/project-5-answers.md`, answers 1 to 6 and the approved playback) are binding, and so are the owner's answers to the novice-persona review (`novice-answers.md` there, cited as novice answer n; answer 7 replaces answer 1's always-on Apps link). The controller's rulings after the builder check (`progress.md` there, "Builder checks project 4 … + project 5") and the update round's cross-doc rules (`doc-updates.md` there) are worked in. So is the owner's answer to the HDD-OSD research (`hdd-osd-128gib-report.md` there): "Fence installs, in 0.12.0", one limit function built in Task 2c, which the move uses. The UX adviser's spec beside it (`project-5-ux-advice.md`, "the advice", cited as advice §n) gives the UI and its texts; texts quoted from it are verbatim, and its numbers are examples (a 128 MB `+OPL` with 124 MB used in 1,240 files, Free HDBoot's menu starting Open PS2 Loader, Loadout Bay and HDLGameInstaller from it, Loadout Bay 0.12.0 at 192.168.77.2). The research `Documents\Loadout-Research\opl-partition-grow\report.md` ("the study", cited as study §n) gives the safe order and the ps2sdk calls. Where they differ, the answers win, then the advice, then the study. "Calls I made" at the end lists what none of them settled, so the owner can check each one.

Project 1's design lists "Making, deleting, resizing or formatting partitions" as never in scope. The owner's later answers (project 4 answer 1, project 5 answers 1 to 4) replace that line: Loadout Bay makes and removes partitions, behind the guard and a warning, and never on an APA-Jail disk.

## Intent and why

OPL keeps its apps, art, game settings and memory cards in one partition, `+OPL`, which OPL makes 128 MB. On the owner's console it has 2.7 MB free. Saving a Loadout Bay update there needs about 3.5 MB, as the new file is written whole beside the old one before it replaces it. So the update at Connect can't be saved, and Loadout Bay runs from memory until the PS2 is switched off. Each game installed adds its art and, with Give memory cards, an 8 MB card; apps from the Apps page need room too. OPL's partition is full long before the hard disk is.

The study found that growing `+OPL` where it is puts it at risk: the grow rewrites `+OPL`'s own header, and a torn write there made `+OPL` unmountable in tests; the result has sub-partitions, and OPL stops using its memory cards on a partition of more than five parts; wLaunchELF switched off its Expand because it corrupted disks. Moving is safe: a new partition in one piece, a full copy, a full compare, and only then one atomic rename that tells OPL where its files are. Until that rename OPL uses `+OPL`, whatever happens; after it OPL uses a complete copy. The move never writes to `+OPL`, so `+OPL` is also the way back.

The owner (answer 1) wants the move offered where room runs out, and also at any time, "when the user wants to change partition size for no particular reason".

## Goals

- **"Change OPL's partition size…"** in every message that says OPL's partition lacks room (an app, a memory card, artwork, a Loadout Bay update) and on OPL's partition on PS2 Setup's Files tab, whatever the free space; beside OPL's free space on the Apps page only while OPL's partition is getting full (answer 1, with novice answer 7).
- **One dialog**: the sizes that can work now, from 512 MB up to what the disk allows and at most 8 GB, smaller ones included when they hold what OPL has now; 1 GB to start with; the steps; the free space afterwards; how long it takes; keep the PS2 on (answers 1 and 4).
- **Loadout Bay does the whole move once it is told to**: makes the new partition under the next free name (`+OPL2`, `+OPL3`, …), copies everything, compares every file, switches OPL to it with one rename of `__common/OPL/conf_hdd.cfg`, points the start-up menu's items at the new partition (the old file kept as `.bak`), and restarts itself from there (answers 2 and 4).
- **It finishes by itself when the PC loses its connection**, shows the result on the TV, and the next Connect reports it (answer 5).
- **A PS2 switched off at any moment leaves OPL with a complete partition.** Before the switch OPL stays on `+OPL`; the next Connect removes the half-made partition, says so, and offers to start again (answer 4). After the switch, with the menu not yet changed, the next Connect offers **Finish…**, one click (answer 6).
- **`+OPL` stays whole.** "Switch OPL back to +OPL…" undoes the move after a warning, with the menu items pointed back (`.bak` kept). `+OPL2` stays until it is removed on the Files tab (answer 3).
- **Moving again** works from whichever partition OPL uses (answer 4).
- **Every file the move replaces on the PS2 is also kept on this PC**, dated: each menu file and `conf_hdd.cfg`, copied before the move as project 2 copies a file before a save (the cross-doc rule, novice answer 2).
- **The partitions OPL left are named as OPL's backups**, with their size, on the Files tab and in the result, so the disk they take is never a surprise (novice review, P5).
- **Nothing on APA-Jail disks** (answer 4).

## Non-goals

- Growing a partition in place, partitions in several pieces, sizes under 512 MB or over 8 GB (approach B; the owner's range).
- Moving OPL when it keeps its files in a folder of `__common` (a partition name without `+`).
- Typing the new partition's name; making any partition OPL's other than the one OPL left last.
- Taking what changed since the move along on Switch back (saves, apps, art). Switching to `+OPL2` again brings it back.
- Removing `+OPL` in this flow, or offering to. The Files tab removes partitions.
- Games' partitions, and anything outside OPL's partition, `conf_hdd.cfg` and the launchers' menu files.
- Other programs' settings that name `+OPL` (wLaunchELF's own shortcuts, a PC tool's settings). They go on working with `+OPL`, which stays.
- Drivers a launcher loads from OPL's partition: never repointed.

## Anti-goals (a failure even if it works)

- OPL finding, at any moment, no partition, a half-copied one, or one with a file that differs from the original.
- `conf_hdd.cfg` rewritten in place, missing for any moment, or without `hdd_partition=` as its first line.
- Any change to the partition OPL leaves during a move, beyond the log sector that every PFS mount writes (OPL's own start writes it too).
- Removing a partition Loadout Bay didn't make for this move, or the one `conf_hdd.cfg` names.
- A menu file written when it changed since Loadout read it, written without its `.bak` and its dated copy on this PC, or rewritten when Loadout can't read every line of it.
- A save made after the move lost. Switch back leaves it in `+OPL2`, and switching to `+OPL2` again brings it back.
- An install, a Loadout Bay update or any other write in the middle of a move.
- A step the user has to take on the PS2, other than keeping it on.

## Constraints

- **One piece, a power of two.** APA parts are 128 MB up to `HDIOC_MAXSECTOR`: 1 GB on a 40 GB disk, 2 GB on 80 to 120 GB, 4 GB on 160 to 250 GB, 8 GB from about 300 GB (calculated, study §1). Each part starts on a multiple of its own size, and the driver pads with `__empty` partitions. `HDIOC_FREESECTOR` is Sony's estimate and decides nothing here.
- **PFS as OPL makes it**: zone 8192, format arguments `{8192, 0x2d66, 0}`. OPL's in-game memory cards work out sector addresses from 8 KB zones, and a card's file must be in at most 10 runs (study §2).
- **How OPL finds its partition**: only by `__common/OPL/conf_hdd.cfg` (`hdd_partition=`), `+OPL` without it. OPL-Launcher (HDD-OSD's and PSBBN's OPL icons) reads only its first line, takes everything after the `=`, and loads the partition root's `OPNPS2LD.ELF`. A file cut short without `hdd_partition` gives OPL a garbage name; a name that doesn't exist makes OPL create a new 128 MB partition under it. So the switch is one rename, made only once the new partition is complete (study §2, §3).
- **The name** starts with `+`, so OPL's folders sit at the partition's root (OPL checks only that); at most 32 bytes, in Loadout Bay's set for OPL's partition (letters, digits, `+ _ . -`).
- **The APA journal fix is in** (project 1's Task 3, 0.12.0-dev.26: the journal replayed at start, and PR #976's guard for a partition list that ends off a 128 MB boundary). One deferred finding of that task matters here, as the size rule counts on it: `partition_list_end` in `ps2/src/install.c` stops at an entry with an empty name and so under-counts the list's end. Its fix is in the shared Loadout Bay foundation task that opens project 3's plan, so it is in before this project.
- **The 128 GiB fence is Task 2c's limit function** (the owner's "Fence installs, in 0.12.0"): the jail end, and 128 GiB (sector 268,435,456) on a disk with Sony's HDD-OSD or original PSBBN markers, known 48-bit HDD-OSD copies let through by their hash, fenced when `__system` can't be read. `PART_LIST`'s fit function and `PART_MAKE` use it, and so does the move; this design has no fence wording of its own.
- **Two partitions mounted at once** need ps2fs loaded with `-m 2`; today it mounts one (`-o 4 -n 20` in `main.c`). The IOP's memory is tight (main.c's note on the hard disk cache), so it is measured in PCSX2 first. If `-m 2` doesn't fit, the move copies with one mount at a time (below); the feature doesn't wait for it (ruling).
- **A memory card write isn't whole or nothing.** Loadout Bay replaces a card file by copy, delete, copy (the old file to `.bak`, the old file deleted, `.part` to the name). A card pulled or a PS2 switched off in that window leaves the name missing or cut short, with `.bak` whole. No text here may say otherwise (cross-doc rule).
- **`__common/OPL/conf_hdd.cfg` is Never for every path command**, and its `OPL` folder can't be deleted or renamed (the Files design's guard change 2, with the reason "OPL finds its partition through a file inside this folder."). Only the move's own commands change it, inside Loadout Bay.
- **Loadout Bay serves one connection at a time, on one thread.** A long job runs in small steps between requests, as a game's install check does, and must not depend on a connection.
- **The protocol stays 8.** New commands get the next numbers after those projects 3 and 4 take; an older Loadout Bay answers them `-ENOSYS`. Loadout 0.11.x keeps working with the new Loadout Bay before and after a move, as its file commands follow `conf_hdd.cfg`.
- **Built after projects 2 to 4** (answer 4): it reuses project 2's menu reading and writing and its dated PC copies, and project 4's Files tab, `PATH_TREE`, partition list, make and remove, and fit function. The four designs are approved as a set; plans are written one project at a time, each after the one before has landed, in the order 2, Task 2c, 3 (opening with the shared Loadout Bay foundation task), 4, 5. So this project's command numbers and type names come from real code, not from these drafts.
- **A connection per action** (project 4's ruling): the move's staging and its start go on one fresh connection; Loadout watches the job on another.
- **PCSX2's disk is 40 GB**, so PCSX2 can test 512 MB and 1 GB pieces only.
- **Loadout's rules.** Version `0.12.0-dev.N` per executable change; the README in the same commit as every user-visible change (ReadmeTests); public text tone; the owner does nothing by hand; an independent UX agent reviews the built UI from screenshots; every bug reproduced in PCSX2 first; the owner's console only with the owner's OK.

## Approaches considered

A. **Move to a new single-part partition, done inside Loadout Bay (chosen with the owner).** Loadout Bay makes the partition, copies everything, compares every file, switches `__common/OPL/conf_hdd.cfg` atomically (`.part`, then one rename), points the menu items at the new partition, and restarts from the new place. The move runs inside Loadout Bay, so it finishes by itself if the PC drops. `+OPL` is never written and stays the way back. The study proved the order on disk images with about 520 power-cut points.

B. **Grow `+OPL` in place with sub-partitions (not chosen).** It rewrites `+OPL`'s own APA header, and in the study a torn write there left `+OPL` unmountable. OPL's memory cards stop working past five parts. wLaunchELF switched its Expand off because it corrupted disks, and ps2sdk's own check wrongly "repairs" multi-part volumes until PR #976 lands.

C. **Loadout copies the files over the network and Loadout Bay only switches (not chosen).** Every byte crosses the network twice, out to the PC and back to the new partition, so it is several times slower, and the PC must stay connected throughout, which answer 5 rules out.

## What the design rests on

From the study, the advice §0 and Loadout Bay's code:

- **Every OPL reads `conf_hdd.cfg`.** An OPL started from `+OPL` after the switch uses `+OPL2`. So a menu item left pointing at `+OPL` still works: it starts the program as it was at the move, and that program uses `+OPL2`. A menu Loadout can't change is a note in the warning, never a refusal.
- **In a game, OPL writes its memory cards by disk sector, not through the file**, so a card's file date doesn't change when a game saves. Loadout can't tell what changed in a partition since the move; Switch back's warning is general.
- **Loadout Bay reads `loadout-bay.cfg` and saves its updates beside the file it was started from.** A copy started from `+OPL` must restart from `+OPL2`, or its next update lands in the partition OPL left. A copy on the USB stick needs no restart. The copy in `+OPL2` has the same `loadout-bay.cfg`, so it comes back at the same address.
- **A Loadout Bay too old to move OPL can be the one that couldn't be updated for want of room.** `BayUpgrade.RunAsync` with `save: false` already starts a new one from memory without saving it.
- **HDD-OSD's and PSBBN's OPL icons follow `conf_hdd.cfg` by themselves**, as the root `OPNPS2LD.ELF` is copied with everything else.
- **Sony's 28-bit software can't reach past 128 GiB**: HDD-OSD softlocks and original PSBBN freezes once the partition list goes past it (`hdd-osd-128gib-report.md`). Task 2c's limit function keeps every new partition, the move's included, within it on such disks.
- **The game check already outlives its connection**: `serve_session` finishes a check whose connection ended. The move goes further: it keeps running while no one is connected, and later connections watch it.

## The design

### Where the action shows

As advice §1, which follows answer 1, with novice answer 7 for the Apps page:

- **Label**: "Change OPL's partition size…". On the Files tab's header, where the partition's name stands at the left already, the link reads "Change size…".
- **Shown** only while Loadout has read the PS2 this session, the PS2 has a hard disk with OPL's partition, that partition's name starts with "+", and the disk isn't APA-Jail. Where it isn't shown, the messages stay as they are today.
- **Disabled, with the reason beside it**, rather than refused after a click (the cross-doc rule that a refusal shows at the control): its tooltip gives the reason, and on the Files tab the same reasons as advice §1.5.
  - APA-Jail (Files tab only, as elsewhere it isn't shown): "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't change OPL's partition on it."
  - No "+" (Files tab only): "OPL keeps its files in a folder of __common, which other programs share, so Loadout doesn't move them."
  - A copy runs on the Files tab: "Wait for the copy to finish."
  - Loadout Bay installs a game: "Loadout Bay is installing a game. OPL's partition can be changed when it's done."
  - PS2 Setup has unsaved changes: "Save or undo your PS2 Setup changes first: changing OPL's partition changes the start-up menu and reads the PS2's setup again."
  - A move or switch already runs: the link is hidden, as the page shows the job.
- **Apps page, the read status** ("✓ 4 apps in OPL's Apps tab" / "Loadout Bay 0.12.0 at 192.168.77.2 · 3.8 MB free in OPL's partition"): the link sits at the panel's right end, as Install's "Eject X:" does, **only while OPL's partition is getting full** (novice answer 7): while its free space (`CONSOLE_INFO`'s `opl_free`) is less than the room Loadout keeps for Loadout Bay's next update (`AppInstaller`'s `LoadoutBayUpdateRoom`) plus 16 MB. On the owner's console (2.7 MB free) it shows; after a move to 1 GB it doesn't.
- **Every doesn't-fit message**, always (answer 1, novice answer 7; advice §1.2 to §1.5):
  - Apps: "NHDDL doesn't fit", "NHDDL and Loadout Bay don't fit", "Loadout Bay doesn't fit", "NHDDL doesn't fit yet"; the Make room question gets the aside.
  - Installed Games: Give memory cards…'s note ("Needs 48 MB, but OPL's partition has 3.8 MB free. …") gets the aside; "Loadout Bay wasn't updated" carries the link, and its flow starts with the from-memory step below.
  - Artwork: Send to the PS2's result, when a file wasn't sent for want of room.
  - Install: the finished queue's status, when a game's art or card wasn't put on the PS2 for want of room. Never while the queue runs.
  - PS2 Setup: the Files tab's "There isn't room in +OPL" status; the Memory cards tab's notes for an OPL card that lacks room (aside) and its "There isn't room" status (link).
  - The messages' own words don't change. "Remove an app you don't use, then try again." stays; the link is the other way out.
  - Opened from such a message, the dialog lists only the sizes that leave room for what didn't fit. When none does, the "no size" message (below) says why, so the link never leads nowhere.
- **Files tab**, always: OPL's partition's header, "3.8 MB free of 128 MB · Change size…", and its row's right-click menu, "Change OPL's partition _size…", under Remove partition… (the "Hard disk ▾" button of novice answer 10 keeps Make partition… and Remove partition… only).
- **The dialog aside** (B2): a LinkButton at the left end of a QuestionDialog's button row, "Change OPL's partition _size…", shown while that dialog's note says OPL's partition lacks room. Choosing it closes the dialog as Cancel does (nothing changes) and starts the flow.
- **A link on any status** (B1): PageStatus gets a link (label and action), drawn as Eject is today; it replaces the Eject-only fields.

### Before the dialog

In this order. Points 1 and 2 are normally the link's disabled states above; they show as messages only when the state changed between showing the link and the click.

1. **Loadout Bay installs a game**: Warn status "Loadout Bay is installing a game" / "OPL's partition can be changed when it's done." No dialog.
2. **PS2 Setup has unsaved changes**: advice §2.3's message, "Save or undo your PS2 Setup changes first" / "Changing OPL's partition changes Free HDBoot's menu and reads the PS2's setup again. Changes you haven't saved would be lost: 3 in OPL's settings, 1 in Free HDBoot's menu." (Kind Warn, "OK").
3. **Loadout Bay too old** (`OPL_INFO` answers `-ENOSYS`): "Update Loadout Bay first?" / "Loadout Bay 0.12.0-dev.40 on the PS2 can't change OPL's partition. Loadout puts Loadout Bay 0.12.0 on the PS2 first, as it does when you connect, then goes on." with "_Update Loadout Bay" / "Cancel" (Kind Question, Confirm the default). Loadout saves it when `BayUpgrade.CheckRoomAsync` finds room. Without room it goes on with point 4 by itself.
4. **From "Loadout Bay wasn't updated"**, or point 3 without room: Busy "Starting Loadout Bay 0.12.0 from this PC" / "There isn't room to save it on the PS2 yet, so it runs until the PS2 is switched off." (`BayUpgrade.RunAsync` with `save: false`). The dialog's last step then reads "5. Restart Loadout Bay from +OPL2 and update it there to 0.12.0". If the dialog is cancelled, that copy runs from memory until the PS2 is switched off; that is harmless, so nothing says more.
5. **The read**, shown after 300 ms: Busy "Reading OPL's partition" / "Loadout Bay at 192.168.77.2 counts what's in +OPL and the room on the hard disk.", with Cancel in the command bar, which puts the page's status back. It is `OPL_INFO` (sizes, names, the record) and project 4's `PATH_TREE` on OPL's partition's root (files, folders, bytes, files of 4 GiB or more), which already reports as it counts and stops on Cancel. A failure: Error "Couldn't read OPL's partition" / <message> " Nothing changed."
6. **No size can be offered**: advice §2.2's message instead of the dialog (Kind Warn, "OK"), by the reason Loadout Bay gives:
   - the free space: "There isn't room for a new OPL partition" / "A partition for OPL needs 512 MB in one piece, and the largest free piece on the hard disk is 300 MB. Removing games you don't play, on Installed Games, frees room."
   - a list end off the boundary with no gap that fits: "Loadout can't add a partition to this hard disk" / "Another program laid out its partitions in a way the PS2 can't add one after. Loadout leaves the hard disk as it is, and OPL's partition stays as it is."
   - already the largest, and nothing smaller holds it: "OPL's partition is as large as Loadout makes it" / "+OPL is 8 GB, the most Loadout gives OPL, and a smaller partition wouldn't hold the 7.9 GB in it." (or the one-piece form of advice §2.2).
   - Opened from a doesn't-fit message, the same three by the same reasons, with the size that would leave room for what didn't fit in place of 512 MB: "A partition for OPL with room for NHDDL needs 1 GB in one piece, and the largest free piece on the hard disk is 512 MB. …" (wording for the UX review).
7. **Something in OPL's partition Loadout Bay can't copy** (a file of 4 GB or more, from `PATH_TREE`; new): Kind Warn, "OK", "Loadout Bay can't copy everything in +OPL" / "+OPL holds ART/x.png, which Loadout Bay can't copy, so OPL's partition stays as it is." (wording for the UX review). A link, which `PATH_TREE` doesn't tell, is found by the move's own check and refused there (a failure before the switch, with the same sentence).

### The dialog

```
┌──────────────────────────────────────────────────────────────┐
│ ⚠  Change OPL's partition size?                              │
│    OPL keeps its apps, art, game settings and memory cards   │
│    in +OPL, a partition of 128 MB with 124 MB used. Loadout  │
│    Bay copies all of it into a new partition, checks the     │
│    copy, and only then switches OPL to it. +OPL stays as it  │
│    is and the old menu file is kept, so this can be undone.  │
│                                                              │
│    New size  [ 1 GB        ▾]                                │
│    ┌──────────────────────────────────────────────────────┐  │
│    │ 1. Make +OPL2, a new partition of 1 GB               │  │
│    │ 2. Copy everything in +OPL into it, 1,240 files      │  │
│    │    (124 MB), and compare each copy                   │  │
│    │ 3. Switch OPL to +OPL2                               │  │
│    │ 4. Make Free HDBoot's menu start Open PS2 Loader,    │  │
│    │    Loadout Bay and HDLGameInstaller from +OPL2       │  │
│    │ 5. Restart Loadout Bay from +OPL2                    │  │
│    └──────────────────────────────────────────────────────┘  │
│    About 890 MB free after the move, up from 3.8 MB. It      │
│    takes about 3 minutes; keep the PS2 on until Loadout      │
│    says it's done.                                           │
│                                      [Change size] [Cancel]  │
└──────────────────────────────────────────────────────────────┘
```

This is the one warning answer 2 and the playback ask for: what happens, the menu items to repoint, keep the PS2 on.

- **Kind** Warn, **CancelIsDefault**: it changes the PS2's start-up menu; nothing is lost, so no red.
- **Title**: "Change OPL's partition size?"
- **Body**: "OPL keeps its apps, art, game settings and memory cards in +OPL, a partition of 128 MB with 124 MB used. Loadout Bay copies all of it into a new partition, checks the copy, and only then switches OPL to it. +OPL stays as it is and the old menu file is kept, so this can be undone." With several menu files: "…and the old menu files are kept, so this can be undone." With none: "+OPL stays as it is, so this can be undone."
- **Picker** "New size": "512 MB", "1 GB", "2 GB", "4 GB", "8 GB", only those offered.
- **Items**: the steps, redrawn for each size. **Note** (muted): redrawn for each size.
- **Buttons**: "_Change size" / "Cancel". No aside here.
- **Keyboard**: the picker has focus when the dialog opens. Enter and Esc are Cancel; Alt+C is Change size.
- **Item box** (B7): five steps and one "stays as it is" line must fit its 192 px with the longest names; else this dialog's box grows.

#### Which sizes are offered

A size S of 512 MB, 1 GB, 2 GB, 4 GB or 8 GB is listed only when all of these hold (advice §3.3, study §4 step 1). A size that can't work is never in the list.

- S isn't the size of OPL's partition now (its main partition and sub-partitions together).
- S is no more than `HDIOC_MAXSECTOR` (one piece) and 8 GB.
- S fits now, by `PART_LIST`'s fit function (the Files design): an `__empty` partition of at least S, which the driver takes first; or, while the list's end is on a 128 MB boundary, room for S after the end rounded up to a multiple of S (`roundup(end, S) + S` within the disk). With the end off the boundary, only gaps count.
- The place S would take ends within Task 2c's limit (the jail end; 128 GiB on a disk with Sony's HDD-OSD or original PSBBN markers).
- S holds what OPL's partition holds now: the free bytes PFS gives a fresh partition of size S (a table the builder measures, per size) are at least the bytes in use now (zones in use × 8 KB), plus the room Loadout keeps for Loadout Bay's next update (`AppInstaller`'s `LoadoutBayUpdateRoom`, the same room Files' copies into OPL's partition keep), plus a margin the builder measures. Smaller sizes are listed when they hold it.
- Opened from a doesn't-fit message, S also leaves room for what didn't fit.

In increasing order. Loadout Bay's fit function and limit function are each written once, shared with `PART_LIST` and `PART_MAKE`, and tested on the PC.

#### Where the size starts

As advice §1.6: on 1 GB. When 1 GB isn't listed, the smallest listed size bigger than now; failing that, the largest listed. Opened from a doesn't-fit message, on the smallest listed size (each one leaves room for what didn't fit).

#### The steps

Numbered as the progress numbers them (advice §3.4):

1. "1. Make +OPL2, a new partition of 1 GB"
2. "2. Copy everything in +OPL into it, 1,240 files (124 MB), and compare each copy"
3. "3. Switch OPL to +OPL2"
4. One step for each menu file Loadout changes, in the order the PS2 reads them (`EffectiveFiles`), naming the items whose paths are in OPL's partition by their names in the menu, in its order:
   - "4. Make Free HDBoot's menu start Open PS2 Loader, Loadout Bay and HDLGameInstaller from +OPL2"; with one item "4. Make Free HDBoot's menu start Loadout Bay from +OPL2"; with more than four "…start Open PS2 Loader, Loadout Bay, HDLGameInstaller and 3 more from +OPL2".
   - A menu on a card or the stick names its place: "4. Make FreeMcBoot's menu on memory card 1 start OPL from +OPL2".
   - PS2BBL, with the apps and their buttons: "4. Make PS2BBL start Open PS2 Loader (no button) and Loadout Bay (L2) from +OPL2". A FreeMcBoot or Free HDBoot button (`LK_…`) is named the same way after the items.
5. Only while Loadout Bay runs from OPL's partition: "5. Restart Loadout Bay from +OPL2" (from the from-memory start: "5. Restart Loadout Bay from +OPL2 and update it there to 0.12.0").

After the steps, unnumbered, for each menu Loadout leaves as it is (a multi-install card, a file it can't read every line of, a place the guard never changes): "FreeMcBoot's menu on memory card 1 stays as it is: Loadout leaves a multi-install card alone. It goes on starting OPL from +OPL, which still works." The reason part is "Loadout can't read every line of FREEMCB.CNF" for an unparsed file, or the guard's reason for a place it never changes.

No step and no line for HDD-OSD's or PSBBN's OPL icons.

#### The note

Sentences in this order (advice §3.5):

1. Always: "About 890 MB free after the move, up from 3.8 MB." For a smaller size: "About 380 MB free after the move, down from 7.4 GB." Free space rounded down to two figures: "3.8 MB", "890 MB", "7.4 GB".
2. Only on the largest size listed, when it is under 8 GB: "Loadout makes OPL's partition in one piece, which on this hard disk is 1 GB at most." or "The hard disk has room for a partition of 2 GB at most."
3. Only on the smallest size listed, when it is over 512 MB: "Smaller sizes wouldn't hold the 620 MB in +OPL."
4. Always: "It takes about 3 minutes; keep the PS2 on until Loadout says it's done."
5. When a menu on a card or the stick changes: "Leave memory card 1 in the PS2 until then, too." / "Leave the USB stick in the PS2 until then, too." With sentence 4 this is project 3's full sentence for a card write ("Leave the card in the PS2, and the PS2 on, until Loadout says it's done."), which the review asks every card write to use.
6. When moving again while an older partition OPL used is still on the disk (novice review, P5): "+OPL, an older backup of OPL's (128 MB), stays on the hard disk too; the Files tab can remove it." One sentence for each such partition, up to two, then "and 2 more older backups".

**Time** (advice §3.6): the bytes in OPL's partition over one copy-and-compare speed, plus 30 seconds. "It takes less than a minute"; "It takes about 1 minute", "It takes about 3 minutes" (whole minutes, rounded up); from an hour, "It takes about 1 hour 10 minutes" (to the next 10 minutes). The builder measures the speed in PCSX2 and on the owner's console, and errs long until then (B4).

#### Variants

- **Moving again**: the source is whichever partition OPL uses now, and the texts name it, "…in +OPL2, a partition of 1 GB with 1.0 GB used…", with the next free name in the steps, "1. Make +OPL3, …".
- **Loadout Bay from the USB stick** (or a card, or `__common`): no step 5.
- **No menu starts anything in OPL's partition** (OPL started from a card, or from HDD-OSD's icons): no step 4, and no menu sentence in the body.

#### Change size

Loadout first copies each file the move will replace to this PC, dated, in the same place and form as project 2's copies before a save (novice answer 2; the review suggests `Documents\PS2 Files\Settings\<date>\`): each menu file it changes, and `conf_hdd.cfg`. So "Restore previous menu…" on the Start-up menu tab can pick the menu from before the move, and Finish… can rebuild a menu file a cut card write left broken. A copy that fails stops the move before anything is sent ("Loadout couldn't keep a copy of FREEHDB.CNF on this PC: <message>. Nothing changed."). Then, on one fresh connection, Loadout stages each menu file's new text with Loadout Bay (`OPL_STAGE`) and sends `OPL_MOVE` with the confirmed flag, the size, the new name the dialog showed, the PC's date and a run tag. Loadout Bay checks everything again before it changes anything. A refusal then (the name taken meanwhile, the size no longer fits, a menu file changed since the read) changes nothing and shows as a failure before the switch (below), with its link.

### What Loadout Bay does, in order

The study's order (§3, §4) as one job inside Loadout Bay. `P` is OPL's partition now, `N` the new one.

0. **Checks, before anything changes.** No other job runs and no install is open. The disk isn't APA-Jail. `P` (from `conf_hdd.cfg`, else `+OPL`) starts with "+". `N` is still the first free name and the size still fits. Each staged menu file is a launcher settings file of this connection's setup, the guard calls it Confirm, and it still holds the text Loadout read (by its hash). `P` holds nothing Loadout Bay can't copy (a link, a file of 4 GiB or more). Any failure is a refusal, and nothing changed.
1. **The record.** Loadout Bay writes `__common/OPL/loadout-opl.cfg` ("the record", below): a move from `P` to `N` has started, with its id, size and date. If it can't be written, the move is refused, and nothing else changed.
2. **Make.** `fileXioOpen("hdd0:+OPL2,,,1G,PFS", FIO_O_RDWR | FIO_O_CREAT)`, then close: one part, never `HIOCADDSUB`. Loadout Bay checks where it went against Task 2c's limit, as `PART_MAKE` does, and removes it if it ends past it. It formats `N` with `{8192, 0x2d66, 0}`, then writes its mark `loadout-move.cfg` (the record's id) at `N`'s root. These are `PART_MAKE`'s functions inside Loadout Bay, not its wire command.
3. **Copy.** `P` mounted read-only, `N` read-write. Every folder and file, `VMC` first so each card lands in one run, one file at a time, in chunks of 64 to 256 KB. Each folder's listing is read into memory and closed before Loadout Bay goes into it, as folder handles count against ps2fs's open files. Every name PFS holds is copied, `.bak` files included. A mark in `P` (left by an earlier move) isn't copied; nothing else is left out. File dates are kept where PFS lets them be set.
   - **With one mount at a time** (when `-m 2` doesn't fit the IOP's memory; the controller's ruling): Loadout Bay reads as much as a buffer in its own memory holds (several MB) from `P`, unmounts it, mounts `N` and writes it, and so on. Each mount of `P` writes its log sector, as OPL's own start does, and nothing else. Slower; the time estimate is measured for the way that ships.
4. **Compare.** `N` synced, both unmounted, both mounted read-only again. The folders' names, each file's size and every byte are compared (or a CRC32 of each side: the builder's choice; with one mount at a time, a CRC32 of every file of `P`, then of `N`, then the two lists). Every `VMC/*.bin` must be in at most 10 runs (`files_runs`). Both unmounted.
5. **Switch.** `__common` mounted read-write; `OPL/conf_hdd.cfg` read (a missing file reads as `+OPL`). Its old text is copied to `conf_hdd.cfg.bak`. `conf_hdd.cfg.part` is written with `hdd_partition=+OPL2` as its first line, the old line ending and every other line as they were (a new file in CRLF, as OPL writes), synced and read back. Then one rename of `.part` over `conf_hdd.cfg`, which PFS makes in one journaled step. Sync. Loadout Bay then reads `conf_hdd.cfg` back and goes by what it names, whatever the rename returned. The record then says: switched; OPL's previous partition `P`, since the job's date.
   - Not the PATH commit's order (old file to `.bak`, then `.part` to the name): that leaves a moment without `conf_hdd.cfg`, when OPL would fall back to `+OPL`.
   - This is the point of no return. Cancel ends before it.
6. **Menus.** For each staged file, Loadout Bay checks again that it holds the text Loadout read, then writes it as a Confirm write with `.bak`, through the code `PATH_WRITE` and `PATH_COMMIT` use. On a memory card that is its copy-based form (old file to `.bak`, old file deleted, `.part` to the name), which isn't whole or nothing: a card pulled or a PS2 switched off in that window leaves the file missing or cut short, with `.bak` whole; the next Connect then offers Finish… (below). The record keeps each file's outcome. A file that changed, a card taken out before the write or a write error leaves that file as it was, and the job goes on.
7. **Restart.** The record says done, with the outcome. When Loadout Bay was started from a file in `P`, it restarts from the same file in `N` (below). Otherwise it stays, and its screen says the move is done.

A failure before step 5 unmounts both, removes `N` (`fileXioRemove("hdd0:+OPL2")`), and the record says how the move ended (failed or cancelled, `N` removed or not). OPL is on `P` as before. A stray `conf_hdd.cfg.part` is deleted.

### Progress

As advice §4:

- **On the page it was started from**: its status panel shows the progress, and the page's Cancel sits in its command bar while the move can stop.
- **One job for the whole PS2** (B5): while it runs, every page that talks to Loadout Bay (Apps, PS2 Setup, Installed Games, Install, Artwork) shows the same status and the same Cancel, so the progress is never "on another page". Everything that would ask Loadout Bay for something is off on those pages; Connect again is off. Pages that use only this PC work as usual.
- **Headline** "Changing OPL's partition to 1 GB · 2 of 5" (N of the steps the dialog listed). Details:

| Step | Detail | Bar | Cancel |
|---|---|---|---|
| 1 Make | "Making +OPL2. Keep the PS2 on until Loadout says it's done." | not known | yes (it acts once +OPL2 is made, a few seconds) |
| 2 Copy | "Copying 120 of 1,240 files · 40 of 124 MB · about 3 minutes left" | bytes copied and compared, over twice the bytes | yes |
| 2 Compare | "Comparing 300 of 1,240 files · about 1 minute left" | the same bar goes on | yes |
| 3 Switch | "Switching OPL to +OPL2. This takes a moment and can't be stopped." | not known | no |
| 4 Menu | "Making Free HDBoot's menu start its items from +OPL2." (one step per menu file, as listed) | not known | no |
| 5 Restart | "Loadout Bay restarts from +OPL2, and Loadout connects to it again." | not known | no |
| then | the page's own read, such as Busy "Reading the PS2's apps" | as today | as today |

- The estimate becomes a measured "about 2 minutes left" once a few seconds were timed (the Files tab's rule).
- Loadout asks `OPL_STATUS` about twice a second, on a connection of its own.
- **Cancel** asks nothing: before the switch it is always safe, and the move can be started again. Its tooltip: "Stops before OPL is switched, and removes the new partition. OPL stays on +OPL." While it stops: Busy "Stopping" / "Loadout Bay removes +OPL2. OPL stays on +OPL.", no Cancel; then the Cancelled result. From step 3 on, Cancel is gone. Any connection may cancel.
- **Closing Loadout while it runs** (Kind Question): "Close Loadout while OPL's partition changes?" / "Loadout Bay finishes by itself and restarts when it's done. Keep the PS2 on, and connect again afterwards to see how it ended." "_Close Loadout" / "Cancel".
- **The rail's activity line**, as project 3's card jobs have it (the review's consistency item 9): while the job runs, the rail shows "Changing OPL's partition · 2 of 5" (Switch back: "Switching OPL back to +OPL"), where it shows Install's activity, as a link to the page the job was started from (tooltip "Go to <page>").
- **On the TV**: "Changing OPL's partition. Keep the PS2 on.", with the step and the MB copied; when it ends, the result in a line, as the TV shows an install's.

### The PC loses its connection

Answer 5: Loadout Bay finishes by itself. The job belongs to Loadout Bay, not to a connection:

- A connection that ends, for any reason, doesn't touch the job. Loadout Bay goes on with it between connections, in its main loop.
- Loadout: Warn "The connection to Loadout Bay was lost" / "Loadout Bay goes on changing OPL's partition by itself. Keep the PS2 on, and connect again in a few minutes to see how it ended." Connect again comes back on.
- **Connecting while it runs**: `HELLO` says a job runs, and the page shows its progress again as above, with Cancel while it is before step 3.
- **Connecting after it ended**: the outcome shows once, as in the results below.
- When nobody is connected at the end, Loadout Bay restarts by itself (or stays, from the stick) and its screen shows the result.

### Pointing the start-up menu at the new partition

Answer 2: the menu files change with the rest, the old file kept as `.bak`. Loadout works out the new texts with project 2's menu reading and writing (B6); Loadout Bay writes them.

- **Which files**: the launchers' files the PS2 reads (`LauncherConfigs.EffectiveFiles`) that Loadout can change: it reads every line of them (project 2's strict parse), the guard calls them Confirm, and they are neither on a multi-install card nor unparsed (`ConfigUnparsed`). Each other one gets the "stays as it is" line.
- **What changes**: every value that starts a program from the partition OPL leaves: a menu item's `path1` to `path3` and `arg_` (FreeMcBoot, Free HDBoot, OSDMenu), those launchers' buttons' `LK_<button>_E1` to `E3`, and PS2BBL's buttons. In each path form the launchers accept for a file on the hard disk (`hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF` and the others the builder lists from the launchers' sources, the fixtures and project 2's launcher rules), only the partition's name changes, to the new one. Only when the new partition holds that file. Drivers a launcher loads are never repointed. Project 2's rules for each launcher's file hold here too (exact key spellings, `arg_` lines kept with their item and in their order, OSDMenu's line order and repeated `arg_` lines, never an item copied between a Free HDBoot and a FreeMcBoot file).
- **This project owns the writer for launch-key path values** (the controller's ruling): project 2 leaves the `LK_…` lines alone, so the move brings a small writer of its own that replaces the path in an `LK_<button>_E1` to `E3` value and keeps every other byte of the line.
- **Every other byte stays**, line endings included, as project 2's Save keeps them. The new text must pass the strict parse again, or that file is left as it is (with the "can't read every line" line).
- **FreeMcBoot's menu on the stick and a card** (project 2's novice answer 11, where a save writes both): both files are repointed in the same move, each a step of its own, each keeping its `.bak`.
- **Kept on this PC first**: each file, dated, as project 2 keeps a file before a save (novice answer 2), so Restore previous menu… can pick the menu from before the move.
- **Staged, then written by Loadout Bay.** Before the move Loadout sends each new text with a hash of the text it read. Loadout Bay keeps them in its memory and writes each after the switch, by itself, as a Confirm write with `.bak`, only when the file still holds the text Loadout read. A PC that drops doesn't stop them. A PS2 that goes off loses them: that is the Finish… case, and so is a card file the PS2 went off in the middle of writing.
- **The guard judges each file** at the start and again before the write, so the move gives no client more than a confirmed `PATH_WRITE` already does: a Never file is refused before anything changes.
- After the job, every page reads again on a new connection, so Loadout Bay's guard knows the new menu.

### Loadout Bay restarts from the new place

- Only when Loadout Bay was started from a file in the partition OPL leaves (`CONSOLE_INFO`'s `bay`). From the stick, a card or `__common`, no restart. A copy sent by a PC and running from memory has the `argv[0]` of the copy that started it, and restarts when that is in the partition OPL leaves.
- Loadout Bay reads the file at the same path in the new partition into the memory `ELF_RUN` uses, and starts it as `ELF_RUN` starts a new copy: a second's wait, an IOP reset, `argv[0]` the new place in OPL's form (`hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf`, which both of Loadout Bay's `argv[0]` forms parse), `argv[1]` the run tag the PC sent. The copy started reads its `loadout-bay.cfg` from the new partition and saves its updates there.
- In the from-memory case the file in the new partition is the older Loadout Bay copied from `+OPL`. It starts, and Loadout's usual update at Connect saves the new one beside it, now that there is room ("…and update it there to 0.12.0").
- Loadout, when connected, waits for the run tag as `BayUpgrade` does (90 seconds), then connects and reads as at Connect.
- No answer within 90 seconds: Warn "OPL's partition is 1 GB now" / "But Loadout Bay didn't answer after restarting from +OPL2. Start it from Free HDBoot's menu or OPL's Apps tab, then connect." The old copy in `+OPL` still starts, too.

### Results and failures

All on the page that shows the job's status, and in the log.

**Done** (advice §5.1, with the novice review's item 9 and its P5 item): Ok "OPL's partition is 1 GB now" / "OPL uses +OPL2, with 890 MB free, and Free HDBoot's menu starts it from there. +OPL stays as it was, as OPL's backup (128 MB): Switch OPL back to +OPL… undoes this." With no menu changed: "OPL uses +OPL2, with 890 MB free. +OPL stays as it was, …". With a menu left as it is, one more sentence: "FreeMcBoot's menu on memory card 1 still starts OPL from +OPL." **Link "Switch OPL back to +OPL…"**, which opens Switch back's warning (the way back one click from the result that needs it; the link keeps its name, novice answer 9). The page shown then reads again, keeping this status as its headline as an install's result does (Apps: "4 APPS · 890 MB FREE IN OPL'S PARTITION"); other pages read again when opened; the Files tab opens OPL's new partition when OPL's partition was open before.

**Before the switch: nothing changed** (advice §5.2). Each is an Error, Cancelled a Warn. Headline "OPL's partition wasn't changed"; detail = reason + " OPL uses +OPL as before, and the new partition was removed."

| Case | Reason sentence | Link |
|---|---|---|
| Cancelled (Warn) | "You stopped it before the switch." | none |
| No room after all (`-ENOSPC` at the check or the make) | "There isn't room for a 1 GB partition after all: the hard disk's free space is in smaller pieces." | "Choose another size…" |
| A file in +OPL can't be read | "Loadout Bay couldn't read ART/SLUS_200.62_COV.png in +OPL: the hard disk gave an error there." | "Try again…" |
| A write to the new partition fails | "Loadout Bay couldn't write to the new partition: <message>." | "Try again…" |
| A copy differs | "The copy of VMC/SLUS_200.62_0.bin wasn't the same as the file in +OPL." | "Try again…" |
| A memory card in too many pieces | "OPL's memory card VMC/SLUS_200.62_0.bin landed in too many pieces in the new partition, and OPL couldn't use it there." | "Try again…" |
| The switch itself fails | "Loadout Bay couldn't change OPL's setting in __common: <message>." | "Try again…" |
| A menu file changed since the read (refused at the start; new) | "FREEHDB.CNF changed on the PS2 since Loadout read it." | "Try again…" |
| The record can't be written (refused at the start; new) | "Loadout Bay couldn't write to __common: <message>." | "Try again…" |
| A link in +OPL (refused at the start; new) | "+OPL holds ART/x, which Loadout Bay can't copy." | none |
| The new partition couldn't be removed afterwards | the detail ends "OPL uses +OPL as before. The unfinished +OPL2 couldn't be removed: remove it on PS2 Setup's Files tab." | none |

For a refusal at the start (no room at the check, a menu file that changed, the record, a link), nothing was made, so its detail ends " OPL uses +OPL as before." "Try again…" and "Choose another size…" read again and open the dialog on the size chosen last time ("Choose another size…": the next smaller one listed).

**After the switch: OPL uses the new partition** (advice §5.3):

- **A menu wasn't changed**: Warn "OPL uses +OPL2 now, but Free HDBoot's menu wasn't changed" / reason + " Its items still start the copies in +OPL, which work as before." Reasons: "FREEHDB.CNF changed on the PS2 since Loadout read it.", "Memory card 1 isn't in the PS2." (the review's one name for a card), or Loadout Bay's message. Link "Try again…": the Finish… question for that file (and the restart if it is still to come).
- **Loadout Bay didn't answer after restarting**: as above.

### The next Connect, after the PS2 went off

Answer 4: the next Connect removes the half-made partition and offers to start again. **Loadout Bay does nothing at its start** (the controller's ruling: the owner's words, and no write step at start). At every Connect, from any page, Loadout asks `OPL_INFO`. Loadout Bay reads the record and `conf_hdd.cfg` then and tells what state they are in together; it writes nothing for that. Loadout then does what the table says, shows the finding once as that page's status, before the page's own read, and the log keeps it. A half-done menu shows at every Connect until it is finished.

| The record says | `conf_hdd.cfg` names | `OPL_INFO` tells | At the next Connect |
|---|---|---|---|
| a move before the switch | the partition it left | stopped before the switch | Loadout settles it (`OPL_CANCEL` with no job running): Loadout Bay removes the record's new partition when it is the job's (below) and the record says removed, or not removed. Then 6.1, once |
| a move or a switch back before the switch | the partition it went to | switched, menus left: the rename was made just before the PS2 went off | 6.2, Finish…, until finished; Finish… brings the record up to date |
| switched, menus left | the partition it went to | switched, menus left | 6.2, Finish…, until finished |
| a switch back before the switch | the partition it left | stopped before the switch | Loadout settles it: the record says nothing changed. Then "OPL still uses +OPL2" (below), once |
| done | the partition it went to | done | nothing more |
| done, or anything | another partition | changed elsewhere: something else changed `conf_hdd.cfg`; Loadout Bay never removes the partition it names | the fallback warning (below), once per name |

**Settling** removes a stray `conf_hdd.cfg.part` too. **The job's partition** is removed only when all of these hold: it is the record's new partition; `conf_hdd.cfg` doesn't name it; and it holds the job's mark, or has no file system yet, or holds nothing. These are Loadout Bay's checks on the remove Loadout asks for, so a record and a partition that don't match leave the partition alone ("couldn't remove"). While it removes, the TV says "Removing the unfinished +OPL2. OPL uses +OPL as before."

**A menu file on a card the PS2 went off while writing** (the cross-doc rule for cut card writes): the record says the menus were being written, and the file is missing, or holds neither the text Loadout read before the move nor the new one, while its `.bak` is there. Loadout knows the old text from its dated copy on this PC. The next Connect shows Warn "FreeMcBoot's menu on memory card 1 wasn't saved whole" / "The PS2 went off or the card came out while it was saved. Finish… writes it again, from the copy on this PC." with "Finish…". It is the P5 form of project 2's "Restore previous menu…" offer after a cut card write: one click rebuilds the menu, repointed. A file Loadout has no copy of gets project 2's offer instead.

Texts (advice §6, with the new cases):

- **6.1, removed**: Warn "OPL's partition wasn't changed" / "The PS2 went off before OPL was switched, so OPL uses +OPL as before. Loadout Bay removed the unfinished +OPL2." Link "Try again…" (the dialog, on the size the record kept).
- **6.1, couldn't remove**: the same headline / "The PS2 went off before OPL was switched, so OPL uses +OPL as before. Loadout Bay couldn't remove the unfinished +OPL2: remove it on PS2 Setup's Files tab."
- **6.2**: Warn "OPL uses +OPL2, but Free HDBoot's menu still starts it from +OPL" / "The PS2 went off before the menu was changed. Its items still work: they start the copies in +OPL." Link "Finish…".
- **A switch back cut before the switch** (new): Warn "OPL still uses +OPL2" / "The PS2 went off before OPL was switched back, so nothing changed." Link "Try again…" (Switch back's warning).
- **The fallback warning** (new; the study's "silent fallback", §6): Warn "OPL uses +OPL again" / "OPL's setting in __common names +OPL now, not +OPL2, where Loadout moved OPL on 27 Nov 2026. So OPL shows what +OPL held then, and what changed since is in +OPL2." Link "Switch OPL to +OPL2…" (Switch back's warning, toward the partition the record names). Wording for the UX review.

### Finish…

Answer 6: ask, one click finishes. The question (advice §6.3), Kind Warn, CancelIsDefault:

- Title "Finish changing OPL's partition?"; body "OPL uses +OPL2 already. This is left to do:"
- Items "1. Make Free HDBoot's menu start Open PS2 Loader, Loadout Bay and HDLGameInstaller from +OPL2" and, while Loadout Bay runs from +OPL, "2. Restart Loadout Bay from +OPL2".
- Note "The old menu file is kept. Keep the PS2 on until Loadout says it's done."; buttons "_Finish" / "Cancel".
- Result: Ok "Free HDBoot's menu starts its items from +OPL2" / "OPL's partition change is finished."

Loadout works out the new menu texts again from the files as they are now (for a card file cut short, from its dated copy on this PC), keeps each on this PC first, stages them, and sends `OPL_SWITCH` in its finish form: Loadout Bay writes the menus and restarts as steps 6 and 7 do, and the record says done. For a card file cut short, Loadout Bay's check is that the file is still as Loadout read it at this Connect (missing, or the same cut-short bytes). The item for it reads "1. Write FreeMcBoot's menu on memory card 1 again, starting OPL from +OPL2" (wording for the UX review). The same question is behind the Start-up menu tab's note ("Start them from +OPL2…", below), and Finish works whether or not a move left it to do.

### Switch OPL back

Answer 3: "Switch OPL back to +OPL…" with its warning; the menu items pointed back (`.bak` kept); `+OPL2` stays until it is removed on the Files tab.

**Where** (advice §7.1): the Files tab, with OPL's previous partition open (the one OPL used before the last move or switch): its header reads "3.8 MB free of 128 MB · Switch OPL back to +OPL…"; and that partition row's right-click menu, "Switch OPL _back to +OPL…"; and the move's Done status (its link). Shown only while the record names that partition as OPL's previous one, it is still on the disk and opens, and the disk isn't APA-Jail. Disabled with the same tooltips as Change size… (a copy runs, a game install runs, PS2 Setup has unsaved changes). A Loadout Bay too old: advice §2.3's question with "…can't switch OPL's partition."

**The warning** (advice §7.2), Kind Warn, CancelIsDefault:

- Title "Switch OPL back to +OPL?"
- Body "OPL goes back to +OPL as it was when OPL moved to +OPL2 on 27 Nov 2026. What changed since stays in +OPL2 only: saves on OPL's memory cards, and apps, art and game settings. Switching OPL to +OPL2 again brings them back."
- Items "1. Switch OPL to +OPL"; "2. Make Free HDBoot's menu start Open PS2 Loader, Loadout Bay and HDLGameInstaller from +OPL" (the items whose files +OPL also has); "3. Restart Loadout Bay from +OPL" (while it runs from +OPL2). Unnumbered, when it applies: "Free HDBoot's menu goes on starting NHDDL from +OPL2, as +OPL doesn't have it."
- Note "+OPL2 stays on the hard disk, with everything in it, until you remove it on this tab. It takes a few seconds; keep the PS2 on until Loadout says it's done."
- Buttons "_Switch back" / "Cancel".
- No step that puts the running Loadout Bay in `+OPL` first (advice §7.2's optional first step): after the restart, Loadout's usual update at Connect does the same, with the same room.

**What Loadout Bay does**: Loadout first keeps each menu file and `conf_hdd.cfg` on this PC, dated, as for the move. Then `OPL_SWITCH` toward the record's previous partition, which must exist, open, and start with "+". The record says a switch back started; then step 5's switch (`conf_hdd.cfg` by `.part` and one rename, its old text kept as `.bak`), the record says switched, then step 6's menus (only the paths whose file the partition OPL goes to holds) and step 7's restart. Nothing is copied, made or removed. The UI never names these files.

**Progress, results, failures** (advice §7.3): Busy "Switching OPL back to +OPL · 1 of 3", details "Switching OPL to +OPL.", "Making Free HDBoot's menu start its items from +OPL.", "Loadout Bay restarts from +OPL, and Loadout connects to it again."; no Cancel (seconds). Done: Ok "OPL uses +OPL again" / "With 3.8 MB free, as before the move. +OPL2 stays on the hard disk with what changed since; Switch OPL back to +OPL2… on this tab brings that back." The switch fails: Error "OPL still uses +OPL2" / reason + " Nothing changed." A menu fails: Warn "OPL uses +OPL again, but Free HDBoot's menu wasn't changed" / reason + " Its items still start the copies in +OPL2, which work as before." with "Try again…". No answer after the restart: Warn "OPL uses +OPL again" / "But Loadout Bay didn't answer after restarting from +OPL. Start it from Free HDBoot's menu or OPL's Apps tab, then connect."

**Both ways**: switching back makes `+OPL2` the previous partition, so the action shows on `+OPL2` next; that is how "brings them back" works. A PS2 that goes off during a switch back is in the next-Connect table above; after the rename it is 6.2 with the names the other way round ("OPL uses +OPL, but Free HDBoot's menu still starts it from +OPL2").

### Moving again

The move starts from whichever partition OPL uses, to the next free name: from `+OPL2` to `+OPL3`, to a smaller size too. The partition OPL leaves becomes the previous one; an older one (`+OPL` after a second move) stays, named on the Files tab as an older backup of OPL's (below), and the dialog's note says so (sentence 6). It can be removed on the Files tab by the Files design's rules, after its warning, which names each menu item that would stop working. Menu items are repointed from the partition OPL leaves; items still naming an older one are left as they are, and the Start-up menu tab's note shows them.

### After the move, elsewhere

As advice §8:

- **Apps page**: the free-space line and the summary need a GB-aware size (B3): `AppsPage.Size` gives "1003.8 MB" today; from 1,000 MB it reads "1.0 GB", "7.4 GB". The same in this feature's texts ("512 MB", "1 GB", "3.8 MB", "1.2 GB").
- **Files tab, places pane**, in the Files design's order (the controller's ruling): OPL's partition (`+OPL2` now), the previous partition, `__common`, then the rest by name. The texts for the partitions OPL left are this project's (the novice review's P5 item), and the Files tab carries them:
  - The previous partition: right-hand detail "OPL's backup · 128 MB" (its size, not its free space); tooltip "OPL's backup: OPL used +OPL until 27 Nov 2026. Loadout keeps it as it was, so Switch OPL back to +OPL… can undo the move. 3.8 MB free of 128 MB."
  - An older partition OPL used (from the record's history): detail "OPL's older backup · 128 MB"; tooltip "OPL used +OPL until 27 Nov 2026. Loadout keeps it as it was; remove it here once you don't need it. 3.8 MB free of 128 MB."
- **Files tab, note line** with either open (after the lock note): "OPL used this partition until 27 Nov 2026 and uses +OPL2 now, so OPL doesn't see what changes here."
- **Files tab, Remove partition…** on the previous partition follows the Files design: allowed after its warning, which names each menu item that would stop working (never the last way to start Loadout Bay), and adds the Files design's line for it: "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back." Once it is removed, the record's previous partition is gone, and Switch back isn't shown.
- Without a date in the record, the tooltips and the note say "OPL used it before".
- **Start-up menu tab**: STARTS for a path in a partition other than OPL's names the file and the partition, "OPNPS2LD.ELF in +OPL"; " · not there" is checked only for OPL's partition. When a menu Loadout can change has items starting files in OPL's previous partition that OPL's partition also holds, a muted note under the menu's heading: "2 items start programs from +OPL, which OPL no longer uses." with the LinkButton "Start them from +OPL2…", which opens Finish….
- **Nothing changes** in OPL's settings tab (`conf_opl.cfg` moved with OPL; "conf_opl.cfg on the hard disk, in OPL's partition" stays true) or on Installed Games (its free space drops by the new partition's size).

### Refusals

- **APA-Jail disks** (answer 4): the link isn't shown (disabled on the Files tab, with "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't change OPL's partition on it."), and Loadout Bay refuses `OPL_MOVE` and `OPL_SWITCH` there with `-EACCES` and a reason, whatever the PC sends.
- **OPL's partition without "+"**: not shown (disabled on the Files tab: "OPL keeps its files in a folder of __common, which other programs share, so Loadout doesn't move them."); refused by Loadout Bay.
- **A partition list that ends off a 128 MB boundary**: sizes that would need the end aren't listed; a size that fits a gap still is. With none left, the "Loadout can't add a partition to this hard disk" message. The driver's PR #976 guard keeps Loadout Bay from hanging there in any case.
- **Past Task 2c's limit** (128 GiB on a disk with Sony's HDD-OSD or original PSBBN markers, unless its HDD-OSD is a known 48-bit copy): not listed; checked again after the make, as `PART_MAKE` does.
- **Something Loadout Bay can't copy**: the message in "Before the dialog", point 7.
- **No `__common`**: refused; the builder words it.

### An older Loadout Bay, an older Loadout

- **A Loadout Bay before this project** answers `OPL_INFO` `-ENOSYS`: "Update Loadout Bay first?" as above.
- **An older Loadout Bay started after the PS2 went off** (from a stick, say) knows nothing of the record. It uses what `conf_hdd.cfg` names, as always, and leaves a half-made partition alone. At Connect, Loadout's usual update brings a new one (saved, or from memory without room), and Loadout then asks `OPL_INFO` and does what the next-Connect table says.
- **An older Loadout (0.11.x)** works with the new Loadout Bay before and after a move. During a move its commands get `-EBUSY`.

## Loadout Bay

All of this is executable change: host C tests, `docs/bay-protocol.md`, a new dev version.

### Drivers and mounts

- ps2fs with `-m 2` (two mounts), and `-o` raised if two open files and two folder handles need it, unless project 4 has done this. The builder measures the IOP's free memory after loading in PCSX2 first (main.c's note says 640 hard disk cache entries already broke writes). If it doesn't fit, ps2fs stays at one mount and the move copies with one mount at a time (step 3); the move doesn't wait for it.
- `partition_list_end`'s fix (it must read until an entry of size 0, clearing the entry before each read, so a partition with an empty name doesn't end the count) is in the shared foundation task at the start of project 3's plan; this project only relies on it.
- The make, format and remove functions, the fit function and the partition list are project 4's, and the limit function is Task 2c's, each written once in Loadout Bay.

### The job

- **One job at a time**: a move, a switch, or a finish. It starts only with no install open and no other job running.
- **It runs in steps**: each step does a bounded piece of work (one chunk of a file, one compare chunk, one rename), so requests are answered between them. While a job runs, `serve_requests` waits with no timeout between requests (as it does while a game is checked) and runs a step each time round, and the main loop does the same with no connection, before its `select`.
- **It belongs to no connection.** `serve_session`'s clean-up (unmounting the path commands' partition, forgetting the setup) doesn't touch it. What it needs from the setup (the menu files, their classes, the guard's verdicts, where Loadout Bay was started from) it copies at its start.
- **Its mounts are its own**: `pfs0:` and `pfs1:` as its steps need them (the source and the new partition, then `__common`), within the two ps2fs allows. Nothing else mounts while it runs, as everything else that would is refused.
- **While it runs**, Loadout Bay answers `HELLO` (with the job's flag), the job's own commands, `OPL_INFO` (from the job's state, without mounting), `FREE_SPACE`, `LIST_GAMES` and `READ_ENTRY`. Every other command gets `-EBUSY`: installs, game deletes and updates, the file and path commands, `CONSOLE_INFO`, `READ_SECTORS` and `CHECKSUM_SECTORS`, and `ELF_BEGIN`, `ELF_DATA`, `ELF_RUN` and `ELF_SAVE` (an `ELF_RUN` would reset the IOP in the middle of a copy). The speed test's disk run is refused too. Loadout words the wait: "Loadout Bay is changing OPL's partition, so this has to wait."
- **The TV's Exit and network settings are off** while it runs: Exit would start another program in the middle of the move, and saving the settings mounts a partition.

### The record and the mark

- **The record**, `__common/OPL/loadout-opl.cfg`, beside the setting it describes, in whatever partition OPL uses. One small `key=value` file, written as `.part` and renamed over (PFS's one journaled step), at each change of state. An example after a move:

```
id=5c1e9a02
job=move
from=+OPL
to=+OPL2
size_mb=1024
date=2026-11-27
state=done
previous=+OPL
previous_until=2026-11-27
menu=hdd0:__sysconf/FMCB/FREEHDB.CNF|changed
used=+OPL|2026-11-27
```

- States: for a move `started`, `made`, `copied`, `switched`, `menus`, `done`, or, ending before the switch, `cancelled`, `failed`, `removed` or `not-removed`, with the status and reason; for a switch back or a finish `switching`, `switched`, `menus`, `done`. `menus` is written before the first menu write, so a cut card write can be told. The menus' outcomes: `changed`, `left`, or `failed` with the reason.
- The date is the PC's, sent with the job, as the PS2's clock can be off.
- **The mark**, `loadout-move.cfg` at the root of the partition a move made, holding the record's id. It lets Loadout Bay check that a partition Loadout asks it to remove is the job's. It stays; no move copies it.
- **The record is the only place Loadout Bay keeps OPL's previous partition** (M5): `previous` and `previous_until` for `OPL_INFO`, so the Files tab and Switch back can show it. `used` lines keep every partition OPL left, with the date, so the Files tab can name the older backups and the dialog's note can count them; a `used` partition no longer on the disk is dropped at the next write.

### At Connect

Loadout Bay does nothing at its start. `OPL_INFO` mounts `__common` read-only, reads `conf_hdd.cfg` and the record, and tells their state (the next-Connect table above); with no record, it mounts nothing more than reading `conf_hdd.cfg` does today. Writing happens only when Loadout asks: `OPL_CANCEL` with no job running settles a job that stopped before its switch (removes the job's partition by the checks above, or records that nothing changed; deletes a stray `conf_hdd.cfg.part`), and `OPL_SWITCH`'s finish form brings a switched record up to date.

### Commands

New numbers after projects 3 and 4's; an older Loadout Bay answers each `-ENOSYS`. Names are working names; layouts are the builder's.

| Command | Request | Reply |
|---|---|---|
| `OPL_INFO` | none | `key=value` lines, as `CONSOLE_INFO`: `partition`, `size`, `used`, `free`; `sizes` (those the size rule lists, before the room for what didn't fit, which Loadout adds), `largest_free`, `max_piece`, `limit` (`space`, `piece`, `list_end`, `most`), `next_name`, `bay_here` (1 when Loadout Bay was started from a file in OPL's partition), `previous`, `previous_until`, each `used` partition still on the disk with its size, the record's `id`, `job`, `state` and outcome, each menu file's outcome, the state the record and `conf_hdd.cfg` are in together, and while a job runs, `running=1`. Counting what's in the partition is `PATH_TREE`'s (project 4) |
| `OPL_STAGE` | the 260-byte path header (a launcher settings file), the size and hash of the text Loadout read, an offset and up to 64 KB of the new text | none. Kept in memory until a job takes them or the connection ends |
| `OPL_MOVE` | flags (bit 0, confirmed), the size in MB, the new name, the PC's date, the run tag | none: the job has started. `-EBUSY`, `-EEXIST` (the name), `-ENOSPC` (the size), `-EACCES` and `-ECANCELED` with their reason, and a status of the builder's choice with the file's path for a staged file that changed |
| `OPL_SWITCH` | flags (bit 0, confirmed), the kind (to a partition the record names, or finish), the partition, the PC's date, the run tag | as `OPL_MOVE` |
| `OPL_STATUS` | none | the job: its kind, step, files and bytes done and in all, whether Cancel can act, the current file; when it has ended, its outcome (status, reason, path) |
| `OPL_CANCEL` | none | with a job running: 0, it stops and removes the new partition; `-EBUSY` from the switch on. With none: 0, it settles a job the record says stopped before its switch (above); `-ENOENT` when there is none to settle |

- `HELLO`'s flags get bit 1: a job on OPL's partition runs. Loadout reads it at every Connect; older Loadouts ignore it.
- `OPL_SWITCH` accepts only the record's previous partition or the partition the record says OPL moved to (the fallback case) for a switch, and only the partition `conf_hdd.cfg` names for a finish.
- Without the confirmed flag, `OPL_MOVE` and `OPL_SWITCH` get `-ECANCELED` with "Loadout asks before it changes OPL's partition."
- `CONSOLE_INFO`'s `opl_partition` and `opl_free` follow the switch as they follow `conf_hdd.cfg` today.

### The guard

- The record and a partition's mark are Never for the path commands, with the reason "Loadout Bay keeps its record of OPL's partition here.", so only its jobs write them. The record's folder, `__common/OPL`, already can't be deleted or renamed (the Files design's guard change 2).
- `conf_hdd.cfg` is Never for every path command (the Files design's guard change 2). Only `OPL_MOVE` and `OPL_SWITCH` change it, inside Loadout Bay, and only with the confirmed flag the request carried.
- Each staged menu file is judged as a `PATH_WRITE` of it would be; Never is refused at the start.
- The job writes into the new partition, Loadout Bay's own folder included, as `ELF_SAVE` writes its own file: no path command can.
- Removing partitions follows the Files design: OPL's own partition (the one `conf_hdd.cfg` names) can't be removed; OPL's previous and older partitions can, after `PART_REMOVE`'s warning, which names each menu item that would stop working and is refused when it would take the last way to start Loadout Bay.

### Host C tests (`make -C ps2 test`)

For the parts that are plain C:

- The `conf_hdd.cfg` rewrite: `hdd_partition=` first whatever line it was on, the old line ending (LF, CRLF), other lines kept, a missing file, a file without the key, a value Loadout Bay won't use.
- The size rule over the shared fit and limit functions (whose own tests are project 4's and Task 2c's): `HDIOC_MAXSECTOR` for 40, 120, 250 and 300 GB disks, the 8 GB cap, a disk with Sony's HDD-OSD markers past 128 GiB, the current size left out, the holds rule with its table and margin.
- The next free name, in any case, with `+OPL2` taken by another tool.
- The record: write and read back, every state, the `used` history, and the next-Connect table as a pure function of (record, `conf_hdd.cfg`, the job's partition: there or not, mark, file system, empty), every row; the settle and remove checks.
- Both `argv[0]` forms of the restart path for `+OPL2` and `+OPL10`.
- Staged menu files: a path that isn't a launcher settings file found, a Never class, a stale hash, a card file cut short (finish form).
- The guard: the record and the mark Never for every path command.

### Power cuts, on disk images

The study's method (study §5; tools in `Documents\Loadout-Research\opl-partition-grow\work`, the host build of the vendored driver rebuilt by Task 3 in `work\task3`): Loadout Bay's job code built for the PC against ps2sdk's APA and PFS code and pfsshell's fake IOP layer, on a disk image like the study's (5 GB; `+OPL` 128 MB filled to 3.8 MB free with 253 files and ten 8 MB cards; three game partitions), with `atad_crash.c`'s cut before write k, and torn:

- Every write of the record, the make (padding included), the format, the mark, the switch (the `.bak` copy, `.part`, the rename, the record after it) and the menu writes; the copy sampled (the study took 11 points across 2,989 writes). Both copy modes: two mounts, and one mount at a time.
- After each cut, a "reboot": the driver's start (its journal replayed), OPL's partition lookup and all its files (`oplcheck`), then the next Connect's `OPL_INFO` and, where the table says so, the settle; then `apacheck.py` and fsck with PR #976 (`pfsfsck976`) on every partition.
- Each must hold: OPL finds a complete partition, the old one or the new one, with every file the same as before, already before the next Connect; after the settle no half-made partition stays unless the record says not removed; `conf_hdd.cfg` exists with `hdd_partition=` first; `OPL_INFO`'s state is the table's row for that cut; the APA chain is whole; the partition OPL left saw no write but its log sector (one per mount).
- Then the move again from that state, which must finish (`tests/retry.sh`'s idea), and a switch back cut the same way.
- An 8 GB move on a sparse image of 300 GB, which PCSX2 can't do; and a move on a sparse image of about 200 GB with HDD-OSD's marker, where no size is offered past 128 GiB.

## Loadout

### Core

- The dialog's model, from `OPL_INFO` and `PATH_TREE`: the sizes (with the room for what didn't fit), the starting size, the steps, the note, the time and the "stays as it is" lines; the texts of every result, failure and next-Connect finding, and of Switch back and Finish….
- The menu repoint (B6), with project 2's menu model, plus this project's writer for `LK_…_E1` to `E3` values: which files, which values, each path form, the "holds that file" rule each way, the strict parse after, the hash of the text read, a card file cut short rebuilt from its PC copy.
- The dated PC copies before every move, switch and finish, with project 2's code and folder.
- The state from `OPL_INFO` that every Bay page follows: a job running, the next-Connect finding and what to do about it (settle, Finish…, a warning), OPL's previous and older partitions; and whether OPL's partition is getting full (the Apps link's rule).
- The outcomes shown: Loadout keeps the record's ids whose outcome it has shown, in its settings, and shows each once; a half-done menu shows at every Connect.
- `AppsPage.Size` GB-aware (B3).
- `BayUpgrade.CheckRoomAsync` measures the partition Loadout Bay was started from (`bay`), not OPL's, so a copy started from `+OPL` after the move (a menu Loadout couldn't change) is judged by `+OPL`'s room.

### Client

`LoadoutBayClient` gets the six commands and `HELLO`'s bit; every page's Connect asks `OPL_INFO` when Loadout Bay knows it, and settles what it says. `FakeLoadoutBay` gets them too: the job as a state machine with a simulated disk, failures injectable at each step, a connection dropped while the job goes on, and "the PS2 went off": its memory (staged menus, the running job) lost, its disk (partitions, files, `conf_hdd.cfg`, the record, a card file cut short) kept, and nothing run at its start.

### App

- B1, a link on any PageStatus; B2, the QuestionDialog aside; B5, the one job every Bay page's status and Cancel follow; B7, the item box.
- The dialog, the progress, the rail's activity line, the close question, the results (Done's "Switch OPL back to +OPL…" link), the next-Connect findings, Finish…, Switch back.
- The link's disabled states with their tooltips; the Apps status link only while OPL's partition is getting full.
- The Files tab's header links, right-click items, places pane rows for OPL's backups, and note line; the Start-up menu tab's note.
- Connect again off while a job runs; Loadout's Bay update at Connect never while one runs.

## Testing

- **Host C** and **power cuts on disk images**: above.
- **.NET, Core**, tests that fail first: the size list and the starting size (from a doesn't-fit message too); the steps for Free HDBoot with one, three and six items, a card's menu, PS2BBL's buttons, a Free HDBoot button, the from-memory step 5, no step 4; the "stays as it is" lines (multi-install, unparsed, Never); the note's six sentences and the time words; the Apps link's getting-full rule; the sizes from a doesn't-fit message and the "no size" message's form for it; the repoint on `ps2/tests/fixtures` (FREEHDB-1966.CNF, FREEHDB-sample.CNF, FREEMCB-1966.CNF, PS2BBL.INI), the owner's FREEHDB.CNF layout from Task 9c's tests and OSDMenu's OSDMENU.CNF: each path form, only the partition left, only files the target holds, `arg_` and `LK_` lines (the `LK_` writer: path replaced, every other byte the same), drivers untouched, every other byte the same, the strict parse after; FreeMcBoot's menu on the stick and a card both repointed; a card file cut short rebuilt from the PC copy; Switch back's repoint and its unnumbered line; the dated PC copies made before anything is sent, and a failed copy stopping the move; the GB-aware size; `CheckRoomAsync` by `bay`.
- **.NET, against FakeLoadoutBay**: the whole flow (read, dialog, move, progress on every Bay page, done, the page's read); each row of the failures before the switch, and Cancel at each step it can act; a menu that fails after the switch; no answer after the restart; the connection lost during the copy (the fake goes on; a new connection shows the progress; after the end, the outcome once and only once); Close Loadout; the PS2 off at each state, with the finding and the settle at the next Connect from each Bay page (removed, not removed, Finish…, a card menu file cut short, a switch back cut both sides, the fallback warning), and nothing written by the fake before that Connect; Finish… from 6.2 and from the Start-up menu tab's note; Switch back and to `+OPL2` again; moving again to `+OPL3`, and to a smaller size; an old Loadout Bay (`-ENOSYS`), then the from-memory case; APA-Jail and no "+" (no link, and the fake's refusal); no size (the three messages); the link disabled with its tooltip for a game install, unsaved PS2 Setup changes and a Files copy; Done's link opening Switch back; the backups' rows and the note's older-backup sentence after two moves; `-EBUSY` for other commands during a job.
- **PCSX2**, on a second 40 GB disk image made from a copy of the usual one and chosen in PCSX2's settings while it is closed, so the usual disk keeps its 14 games. `+OPL` filled to about 2.7 MB free (art and cards), the owner's FREEHDB.CNF in `__sysconf/FMCB` as in dev.53's check, Loadout Bay started from OPL's Apps tab (`opl-bay.ps1`). Unique names, so one round settles each check (a test app "Move test 27" before the move, "Move test 28" after it, saves named per round). PCSX2 closed (`pcsx2-close.ps1`) before every pfsshell look, started again with `opl-bay.ps1`. Rounds:
  1. The read: on a 40 GB disk the dialog lists 512 MB and 1 GB; its counts match pfsshell's. First, ps2fs with `-m 2`: the IOP's free memory measured, which decides the copy mode.
  2. A full move to 1 GB. Then, PCSX2 closed: every file in `+OPL2` the same as in `+OPL` (a hash list each side), `+OPL`'s files unchanged, `conf_hdd.cfg` naming `+OPL2` on its first line with its `.bak`, FREEHDB.CNF repointed with its `.bak`. Loadout Bay came back from `+OPL2` (`CONSOLE_INFO`'s `bay`).
  3. OPL, started as `opl-bay.ps1` does, lists the 14 games, its Apps tab lists Loadout Bay and "Move test 27" from `+OPL2`, and art shows. A memory card save: before the move a game with an OPL card (one that boots in PCSX2 from the hard disk) saved; after it, the save loads; a new save is made; PCSX2 closed, `+OPL2`'s card file has changed and `+OPL`'s hasn't.
  4. Switch back: OPL lists the games, the card has only the first save, "Move test 28" (put on after the move, and added to the menu on the Start-up menu tab) isn't in OPL's Apps tab, and the warning had the "goes on starting … from +OPL2" line. Then switch to `+OPL2` again: the newer save is back.
  5. Move again, smaller: from `+OPL2` (1 GB) to `+OPL3` (512 MB).
  6. Cancel during the copy: `+OPL3` gone, OPL on `+OPL2`.
  7. The PC drops: Close Loadout during the copy; the TV shows the progress; Loadout Bay finishes and restarts; the next Connect shows the result once.
  8. The PS2 off (PCSX2 stopped with Stop-Process): during the copy, and during the compare (each: after a restart pfsshell still shows the half-made `+OPL3`; then Connect removes it, the TV says so, and Connect shows 6.1 with Try again…); and after the switch, before the menu, with a test build that waits 10 seconds there (Connect shows 6.2; Finish… writes the menu and restarts).
  9. An old Loadout Bay: one before this project, saved in `+OPL` with too little room for an update, gives "Update Loadout Bay first?", the from-memory start, the move, the restart into the old copy in `+OPL2`, and its update saved there at Connect.
  10. APA-Jail: Task 3's jail mark planted on the test image (`work\task3\pcsx2`): no link, and Loadout Bay refuses the command sent by SpeedTest.
  - A card menu cut short is left to FakeLoadoutBay and the host tests: PCSX2 starts no FreeMcBoot here.
  - Screenshots of the dialog, the progress, each result and the Files tab go to an independent UX agent, as the owner's rule asks.
  - Back to the usual disk image afterwards; the test image is deleted only with the owner's OK.
- **The owner's console only with the owner's explicit OK, when the owner is present**, as the move rewrites OPL's partition pointer and the start-up menu. First a read-only round (the dialog's read, compared with the Files tab). Then, with the OK, the move, which also gives the first measured speed for the time (B4): OPL started from Free HDBoot's menu lists the games, Loadout Bay starts from Free HDBoot's menu and from OPL's Apps tab out of `+OPL2`, a game with an OPL memory card loads its save, and Loadout Bay's update is saved at last.

## README and CHANGELOG

- **README**: in "Manage apps on the PS2", where OPL's partition's room comes up, a paragraph: "Change OPL's partition size…" moves OPL's apps, art, game settings and memory cards to a new partition of 512 MB to 8 GB (as the hard disk allows); Loadout Bay copies and checks everything before it switches OPL, points the start-up menu at the new partition (keeping the old menu file on the PS2, and a dated copy on this PC), and restarts there; `+OPL` stays as it was, as OPL's backup, and "Switch OPL back to +OPL…" (on the result and on PS2 Setup's Files tab) undoes it, while the Files tab can remove the backup; keep the PS2 on until Loadout says it's done; if the PS2 goes off, the next Connect says what happened and offers to start again or finish; not on a hard disk shared with a PC's partitions (PSBBN). PS2 Setup's Files paragraph names "Change size…" and "Switch OPL back to…". In public text tone: "if the PS2 goes off", no alarming words.
- **CHANGELOG**: the 0.12.0 entry.
- ReadmeTests guard the new labels. Version `0.12.0-dev.N` per executable change.

## Left to the builder

- Command numbers and layouts, after projects 3 and 4; the record's and the mark's file names and format; the status for a staged file that changed; the hash for staged menus (SHA-256 if Loadout Bay has one, else size and CRC32).
- `-o` with `-m 2`, and the IOP memory they take, measured in PCSX2 first; if it doesn't fit, the one-mount copy and its buffer size.
- The copy's chunk size; byte compare or CRC32 both sides; folder depth and path length limits; whether PFS lets the copy keep file dates.
- The 16 MB in the Apps link's getting-full rule, if the UX review of the built page asks for another margin.
- How Loadout tells a card menu file cut short from one changed by hand since the move (the record's `menus` state, the hashes of the old and new texts), and the words of that finding.
- The table of free bytes after a format for each size, and the holds margin, measured.
- The speed constant for the time (B4), from PCSX2 at its usual 6x and then the console.
- The full list of path forms per launcher (FreeMcBoot 1.8 and 1.966, Free HDBoot, OSDMenu, PS2BBL), from their sources and the fixtures, and whether their partition lookup ignores case.
- What makes a file Loadout Bay can't copy (links, 4 GB and more, anything else PFS can hold), and the words for it, for the UX review.
- The refusal for a disk without `__common`, and its words.
- The test build's 10-second wait after the switch (never in a released ELF).
- The TV's lines during and after a job.
- Whether PCSX2 takes a sparse disk image large enough for 2 to 8 GB pieces; the host image covers them either way.
- Texts the advice didn't word (the new rows and findings above), in Loadout's tone, for the UX agent's review.
- Log lines for the read, each step, the result and each next-Connect finding and settle.

## Calls I made

One line each, for the owner to check:

1. Changed by the controller's ruling: the next Connect removes a half-made partition (Loadout asks Loadout Bay to settle the job the record names), as answer 4 says; Loadout Bay does nothing at its start.
2. The job runs in steps between requests and in the main loop, so it never needs a connection (answer 5).
3. The record lives in `__common/OPL` beside `conf_hdd.cfg`; a mark in the new partition proves the partition is the job's.
4. The record and the mark are Never for the path commands; only Loadout Bay's jobs write them.
5. Moot as a start-up rule (ruling); kept as Loadout Bay's check on the remove Loadout asks for: only the record's new partition, not the one `conf_hdd.cfg` names, holding the job's mark, no file system, or nothing.
6. `conf_hdd.cfg` is switched by one rename over the old file, its `.bak` made by a copy first, not by the path commands' two renames.
7. After the rename, Loadout Bay reads `conf_hdd.cfg` back and goes by what it names, whatever the rename returned.
8. Loadout works out the new menu texts (project 2's code) and stages them in Loadout Bay's memory with a hash of the text read; Loadout Bay checks them at the start and before each write.
9. A PS2 that goes off loses the staged texts; Finish… works them out again from the files as they are (answer 6).
10. Only paths that start programs are repointed (items' paths and `arg_`, launchers' buttons), never drivers, and only where the target holds the file.
11. Loadout Bay restarts by starting its file in the new partition from memory, with `argv[0]` in OPL's form and the PC's run tag, as `ELF_RUN` does.
12. In the from-memory case the restart starts the older Loadout Bay copied from `+OPL`, and Loadout's usual update saves the new one there (the advice's step 5 text).
13. Switch back has no "Put Loadout Bay in +OPL" step (advice §7.2's optional one): the restart and the usual update do it with the same room.
14. The advice's optional M8 (a Loadout Bay started from a partition OPL left restarts from OPL's copy) is left out: each copy is updated when it runs, and `CheckRoomAsync` now measures the partition it runs from.
15. Replaced by novice answer 7, taken as written: the link is in every doesn't-fit message and on Files' OPL partition whatever the free space; from a doesn't-fit message only sizes that leave room for what didn't fit are listed, and with none the "no size" message says why (the advice's "only while a bigger size can be made" goes).
16. Loadout Bay reports outcomes from its record every time; Loadout shows each once by the record's id; a half-done menu shows at every Connect until finished.
17. During a job, Loadout Bay answers only `HELLO`, the job's commands, `OPL_INFO`, `FREE_SPACE` and the game list; everything else, `ELF_RUN` and `ELF_SAVE` included, gets `-EBUSY` (accepted by the controller).
18. `HELLO`'s flags bit 1 tells every page that a job runs.
19. The TV's Exit and network settings are off during a job.
20. A menu file that changed since the read refuses the move at the start, before anything changes, as well as after the switch (advice §5.3).
21. The new partition keeps within Task 2c's limit function (the owner's "Fence installs, in 0.12.0"), checked before and after the make, as `PART_MAKE` does; this design has no fence wording of its own.
22. The copy takes everything, `.bak` files included, except a mark from an earlier move.
23. A link or a file of 4 GB or more in OPL's partition refuses the move up front, with a message.
24. A Connect that finds `conf_hdd.cfg` naming another partition than the record says shows a warning with "Switch OPL to +OPL2…" (the study's silent fallback).
25. The record's dates come from the PC's clock, sent with each job.
26. The move uses project 4's make, remove and fit functions inside Loadout Bay, not its wire commands; the Files design owns the partition rules and texts (ruling).
27. Project 1's "never make or remove partitions" is replaced by the owner's later answers (project 4 answer 1, project 5 answers 1 to 4).
28. Finish… is allowed whenever a menu Loadout can change starts programs from OPL's previous partition, not only after a cut.
29. The PCSX2 tests run on a copy of the usual disk image, so the README images' disk keeps its 14 games.

Added in the update round:

30. "Getting full", for the Apps status link (novice answer 7), is less free room than Loadout Bay's next update needs (`LoadoutBayUpdateRoom`) plus 16 MB, the review's own example.
31. The link is disabled with its reason as tooltip (a game install, unsaved PS2 Setup changes, a Files copy) rather than refused after a click (cross-doc rule); the messages stay only for a state that changed meanwhile.
32. On the Files tab the link stays on OPL's partition's header and right-click menu; the "Hard disk ▾" button (novice answer 10) keeps Make and Remove partition only.
33. Every file the move, a switch back or a finish replaces (each menu file, `conf_hdd.cfg`) is kept on this PC first, dated, with project 2's code and folder; a failed copy stops the job before anything is sent.
34. A card menu file the PS2 went off while writing is rebuilt by Finish… from the PC copy, repointed, in one click: P5's form of project 2's "Restore previous menu…" offer.
35. The record gains a `menus` state (written before the first menu write) and `used` lines for every partition OPL left.
36. Done carries the link "Switch OPL back to +OPL…" and names `+OPL` as OPL's backup with its size (novice items 9 and P5); the link keeps its name (novice answer 9).
37. The previous partition's Files row reads "OPL's backup · 128 MB", an older one "OPL's older backup · 128 MB"; moving again names the older backups in the dialog's note.
38. The rail's activity line shows the job, as project 3's card jobs do.
39. If `-m 2` doesn't fit the IOP's memory, the copy goes one mount at a time through a buffer, with a CRC32 compare (ruling); `PART_LIST`'s fit function and Task 2c's limit decide the sizes.
40. The move owns the writer for `LK_…_E1` to `E3` path values (ruling); project 2's per-launcher rules hold in the repoint, and FreeMcBoot's menu on the stick and a card is repointed in both.
41. `OPL_INFO` no longer counts; `PATH_TREE` does, and the move's own check refuses a link.
42. `conf_hdd.cfg` is Never for every path command, its folder can't be deleted or renamed (Files' guard change 2); only `OPL_MOVE` and `OPL_SWITCH` change it.
43. The card name is "memory card 1" everywhere in this design's texts (the review's consistency item 1).

## Open for the owner

**Settled at the owner's approval (2026-11-27):** as written: the Done line names the backup and its size but doesn't invite removing it (answer 2 keeps `+OPL` whole as a backup).

1. **Should the result invite removing the backup?** The novice review's Done line ends "Remove it on the Files tab once you're happy." That nudges the user to give up Switch back, while answer 2 keeps `+OPL` "whole as a backup". This design names the backup and its size (Done, the Files row) but leaves the nudge out; the older backups' tooltip alone says "remove it here once you don't need it". Recommended: as written. Alternative: the review's sentence on Done as well.

## Appendix: states

The advice's §9 table (M1 to M28, S1 to S5, A1 and A2) holds as written, with these changes: M1 on the Apps status only while OPL's partition is getting full, and in every doesn't-fit message; M2 adds the Apps status with room enough; M3 (disabled, with the reason) holds on every page for a game install, unsaved PS2 Setup changes and a Files copy; M8 and M9 are normally M3; M10 and M11 are "Before the dialog", points 3 and 4; M21 carries the link "Switch OPL back to +OPL…"; M26 to M28 come from the next Connect's `OPL_INFO` and settle, not from Loadout Bay's start. Added here:

| # | State | Where | What shows |
|---|---|---|---|
| M29 | A menu file changed since the read, found at the start | The page that started it | Failure before the switch, its row, "Try again…" |
| M30 | The record can't be written | The page that started it | Failure before the switch, its row, "Try again…" |
| M31 | Something Loadout Bay can't copy | Click | "Before the dialog", point 7 |
| M32 | A switch back, the PS2 off before the switch | Next Connect | "OPL still uses +OPL2", "Try again…" |
| M33 | A switch back, the PS2 off after the switch, menus left | Next Connect | 6.2 the other way round, "Finish…" |
| M34 | `conf_hdd.cfg` names another partition than the record | Next Connect | The fallback warning, "Switch OPL to +OPL2…" |
| M35 | A job runs, another command asked | Any Bay page | "Loadout Bay is changing OPL's partition, so this has to wait." |
| M36 | A card menu file cut short during the menu step | Next Connect | "FreeMcBoot's menu on memory card 1 wasn't saved whole", "Finish…" |
| M37 | The dated PC copy fails before the move | The page that started it | "Loadout couldn't keep a copy of FREEHDB.CNF on this PC: <message>. Nothing changed." |
| M38 | From a doesn't-fit message, no size leaves room | Click | The "no size" message with the size needed |
