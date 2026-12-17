# PS2 Setup, part 1: OPL's settings and the start-up menu

Date: 2026-11-27. Status: approved by the owner on 2026-11-27. Goes into 0.12.0.

This is project 2 of console control. It builds on project 1's approved design, `docs/superpowers/specs/2026-11-26-console-control-design.md`: Loadout Bay's path commands, its never-brick guard, and Confirm writes that keep the old file as `.bak`. That design is not repeated here.

Sources, in order of authority, all in `.superpowers/sdd/2026-11-26-console-control-part-1/`:

- The owner's answers: `project-2-answers.md` (answers 1 to 12; later ones refine earlier ones) and `novice-answers.md` (answers 1 to 4, 9 and 11 bear on this page).
- The rulings after the builder checks (`progress.md`, tenth session).
- The UX adviser's spec, `project-2-ux-advice.md`, for the page and its texts.
- The novice-persona review, `novice-ux-review.md`: its wording, clutter and consistency fixes are applied here; anything bigger is under "Open for the owner".
- The launcher coverage research, `launcher-coverage-report.md` (G1 and G4 to G11 shape the Start-up menu tab).

"Calls I made" lists what none of them settled, so the owner can check each one.

**Where this sits in the build.** Designs 2 to 5 are approved as a set. Plans are written one project at a time, each after the previous project has landed:

1. Project 2 (this one).
2. Before project 2's build: **Task 2c**, a Loadout Bay coverage fix with the 128 GiB fence. It parses FunTuna's file, holds bigger menus, reads PSBBN's and OSDMenu's hard-disk paths, finds Free HDBoot's and PS2BBL 1.2.0's other files, and guards `BOOT.ELF` on more cards. This page relies on it.
3. Project 3 (its plan starts with a shared Loadout Bay foundation task), then 4, then 5.

## Intent and why

The owner, on 2026-11-26: "If the bay can't control everything on the console, including installations, then make it capable of this." Loadout on the PC should do on the PS2 what today takes the controller and the TV, for Loadout's users and for the developer's own console tests, which should need no TV steps. The owner's hard rules stand: the console is never bricked, whatever way it was hacked, and a dangerous action comes after a modal warning.

The concrete reason for this project came on 2026-11-25. The exFAT check on the owner's console needed OPL 1.2's Settings → BDM Start Mode on Auto, or OPL doesn't list a USB drive's games. That can only be set on the TV, with the controller, and the owner asked: "Can you do this without booting countless times from USB?" OPL 1.2 then saved its settings to memory card 1, and the owner set the start modes right again on the TV afterwards. The same day a test script rewrote PCSX2's `conf_opl.cfg`, and its old values were lost. The README now tells users to set BDM Start Mode on the TV once.

PS2 Setup does this from the PC. It shows which file OPL really reads, changes only the settings you choose, asks first, keeps the old file on the PS2 and a dated copy on this PC, and can restore either. The launcher's start-up menu gets the same treatment, so the programs it starts can be renamed, ordered, removed and added without a launcher's own configurator.

## Goals

- A **PS2 Setup** page in the rail, right after Apps, with two tabs: **OPL's settings** and **Start-up menu**. Projects 3 and 4 add **Memory cards** and **Files** there; the rail grows by this one page in all.
- **OPL's settings: the ones people trip on.** The start modes (BDM, HDD (APA), ETH, Applications), Default Menu, Remember Last Played Game, the BDM devices (iLink, MX4SIO, HDD (GPT/MBR)), and the PS2's network and SMB share (`conf_network.cfg`). Each shows OPL's TV label with one plain line under it (novice answer 1). Every other setting stays exactly as it is.
- The file changed is the one OPL reads, named on the page with the reason. A PS2 without a settings file gets one where OPL will read it: on the hard disk, else on the USB stick OPL starts from, else on memory card 1 with OPL's icon (answer 7).
- Only settings that every OPL on the PS2 knows are shown.
- **Start-up menu: the menu items only.** List the launcher's items (PS2BBL: its buttons); rename, reorder, remove, and add an app on the PS2, the PS2's own menu, the disc, or an item an older version of the menu had (novice answer 3). FreeMcBoot, Free HDBoot, FunTuna, OSDMenu and PS2BBL are covered, each by its own rules.
- Every save asks first. It keeps the old file as `.bak` on the PS2 and a dated copy on this PC (novice answer 2). **Restore previous settings…** and **Restore previous menu…** bring back either.
- A change that hides games or the Apps tab asks with a warning that names what is lost, Cancel first.
- Loadout Bay stays reachable: a change that takes away the last way to start it is refused at the control, with one plain line.
- A save cut short (the card pulled, the PS2 switched off) is found at the next Connect, which offers to restore the previous file.
- Settings can be changed on the hard disk, on both memory cards and on the USB stick in the PS2, wherever the file is. The guard's Never list applies.
- No new Loadout Bay commands.
- It works on a PS2 without a hard disk, as a slim is. That is checked in PCSX2 with no disk.

## Non-goals

- Memory cards as such: browsing, backing up, saves (project 3). Writing OPL's settings file to a card, with the OPL folder it needs, is part of this project.
- The USB stick's files and a browser for the other partitions (project 4).
- The launchers' other options: video mode, colours, ESR paths, FastBoot, whether a menu is switched on, and FreeMcBoot's, Free HDBoot's and OSDMenu's own buttons (their `LK_…` lines).
- Every other OPL setting: theme, language, video, sound, caches, the BDM and ETH prefixes, Ethernet Link Mode, Auto Start, the parental lock; and `conf_apps.cfg`, `conf_last.cfg`, `conf_game.cfg`, `conf_hdd.cfg` and per-game settings.
- Changing what an existing menu item starts, or its fallback paths on their own. Add a new item and remove the old one instead. Add item…'s "Another program on the PS2…" adds a new item for a program already on the PS2, by typed paths.
- Raw text editing of any file.
- HOSDMenu's menu on a PSBBN disk (PSBBN's installer rebuilds it) and OSDMenu's MBR start-up (`OSDMBR.CNF`): read-only.
- wLaunchELF's `LAUNCHELF.CNF`, Crystal Chip BootManager, fruitchip, modchip settings, and app dashboards (XEB+, OSD-XMB, NHDDL's settings and the like).
- A "use this PC" button for the SMB address (a good later idea).
- Loadout Bay's own network settings (`loadout-bay.cfg`).

## Anti-goals (a failure even if it works)

- Any write that can stop the PS2 from starting. The page writes only launchers' settings files, OPL's settings files, and OPL's two icon files into a card's OPL folder that lacks them (one it makes, or one another tool made); a save stopped in a folder it made takes back what it wrote there, one file at a time, never after the card came out. Every write goes through the guard, whose Never list doesn't change.
- A save or restore that leaves no way to start Loadout Bay when there was one.
- A save that hides the PS2's games or OPL's Apps tab after a plain question with Save as the default.
- A line the user didn't change, changed. Comments, the launcher's other options, unknown keys and line endings stay byte for byte.
- A file Loadout can't read every line of, rewritten.
- A value OPL or the launcher wouldn't accept, written. The controls make such a value impossible to enter, so Save is never off for a typing mistake.
- A save without a question, or without the old file kept on the PS2 and on this PC.
- A text that says a card write is whole or nothing. It isn't (Constraints).
- Settings written to a file OPL doesn't read, or a new file that changes which file OPL reads without saying so.
- Items copied between a Free HDBoot file and a FreeMcBoot file, which use different icon maps.
- The SMB password in Loadout's log, in a question or in a status.

## Constraints

- **No new Bay commands** (the owner, at the playback of 2026-11-27). The page uses `CONSOLE_INFO`, `PATH_LIST`, `PATH_CLASS`, `PATH_READ`, `PATH_WRITE`/`PATH_COMMIT` with the confirmed mark, `PATH_MKDIR` and `PATH_DELETE`, as they are. The protocol stays 8. These commands are enough: every overwrite keeps a `.bak`.
- **Task 2c first.** Without it, a FunTuna console, a big UMCS menu or a PSBBN disk makes the whole console unparsed, and Free HDBoot's and PS2BBL 1.2.0's other files aren't found.
- **One backup on the PS2.** Loadout Bay keeps one generation of `.bak` for every file it replaces. Older versions live only in the copies on this PC.
- **A write isn't whole or nothing.** On a memory card, which has no rename, Loadout Bay replaces a file in three steps (`paths_replace`, `paths_move` in `ps2/src/paths.c`): copy the old file to `.bak`, delete the old file, copy the new one into its place. A card pulled or a PS2 switched off in the third step leaves the file missing or cut short. On the hard disk and the stick the same window is two renames long. The next Connect finds it and offers Restore.
- **Memory cards are small and slow.** Files here are 1 to 25 KB. There is no Cancel while one is written.
- **Nothing changes until the next start.** OPL reads its settings when it starts; the launcher reads its menu when the PS2 starts.
- **The setup is read once per connection.** Loadout Bay finds the launchers and their files at the first path command of a connection. A card or stick changed since is seen at the next Connect.
- **One USB stick.** Loadout Bay sees the stick as `mass0`. OPL also tries `mass1` to `mass4`; Loadout looks only at `mass0`.
- **Loadout's rules.** Version `0.12.0-dev.N` per executable change; README in the same commit as every user-visible change (ReadmeTests); public text tone; the owner does nothing by hand; an independent UX agent reviews the built page from screenshots; the owner's console only with the owner's OK.

## Approaches considered

1. **Loadout reads the file through the Bay's existing file commands, changes only the chosen lines, and writes it back as a Confirm write with a `.bak` (chosen; the owner approved "no new Bay commands").** All knowledge of OPL's and the launchers' formats lives in Loadout's Core, tested against real files. A newer OPL or launcher needs a new Loadout, not a new Loadout Bay on every console. The guard still judges every write.
2. **New Loadout Bay settings commands**, such as "set OPL's Applications Start Mode" or "rename menu item 3". The Bay would parse OPL's and every launcher's format in C. Each new setting would need a Bay update and a new ELF on each console. The guard would gain nothing it lacks today. Not chosen.
3. **A raw text editor for the files.** Quickest, and it covers every setting. But a typing mistake reaches the PS2, the user must know the keys, and the owner chose the short list and the menu items only. Not chosen.

## What OPL and the launchers do

The design rests on these facts: OPL master b3a2199 and tag v1.1.0; the launchers' files as Loadout Bay's parser and `ps2/tests/fixtures` show them; and the launcher coverage research (G numbers).

**OPL**

- **Which settings file OPL reads** (opl.c `_loadConfig`, `tryAlternateDevice`; util.c `checkMC`).
  1. The memory card first: `mc?:OPL/conf_opl.cfg`, where `mc?` is card 1 if it has an `OPL` folder, else card 2 if it has one, else card 1 if it is a PS2 card, else card 2. So when card 1 has an `OPL` folder without `conf_opl.cfg`, OPL never reads card 2's; and with card 1 missing, card 2 is the card.
  2. If that card has none: the device OPL was started from (`mass*` the USB stick, `hdd*` the hard disk). A card or anything else is skipped here.
  3. Then the USB stick (`conf_opl.cfg` at the root of `mass0` to `mass4`), then the hard disk: `+OPL/conf_opl.cfg` in OPL's own partition, or `__common/OPL/conf_opl.cfg` when OPL uses `__common`.
- **The file's place locks a start mode.** A file found on the hard disk sets HDD (APA) Start Mode to Auto. A file found on the USB stick sets BDM Start Mode to Auto (and HDD (GPT/MBR) on, if the file was on a BDM hard disk). A file on a card locks nothing.
- **OPL's Apps tab lists `APPS` folders only on devices that are started** (`oplScanApps`). With HDD (APA) Start Mode Off, OPL lists neither Loadout Bay nor the games Loadout installs. Manual still works: the tab shows "Start Device".
- **OPL's defaults with no settings file** (opl.c 1700–1770): every start mode Off, Applications too; Default Menu Apps; Remember Last Played Game off; iLink, MX4SIO and HDD (GPT/MBR) off. Network: DHCP on; PS2 address 192.168.0.10, mask 255.255.255.0, gateway and DNS 192.168.0.1; SMB address type NetBIOS with no name, IP 192.168.0.2, port 445; Share, User and Password empty. (The UX advice gave Share PS2SMB and User GUEST, but those are only the placeholders of OPL's dialog.)
- **Version differences.** BDM Start Mode, iLink and MX4SIO are already in 1.1.0. Only HDD (GPT/MBR) (`enable_bdm_hdd`) is newer: commit 626e5e4, in OPL's master from the merge a626d98 of 2024-12-27 (Beta-2194; Beta-2189 is the last without it). Default Menu changed its numbering in commit b390bb8, in master from the merge 90cb644 of 2024-08-15 (Beta-2109; Beta-2104 is the last with the old numbering): before, 0 BDM, 1 ETH, 2 HDD, 3 Apps; after, 0 to 4 BDM devices, 5 ETH, 6 HDD, 7 Apps, and OPL turns any value above Apps into Apps. So only BDM Games (0) and Apps (7) mean the same to every OPL. OPL 1.2's TV labels "HDD (APA) Start Mode" and "ETH Start Mode" read "HDD Device Start Mode" and "ETH Device Start Mode" in 1.1. The network keys are the same in both.
- **OPL's own rules in its menus** (gui.c). The BDM device switches show only while BDM Start Mode isn't Off. HDD (GPT/MBR) can't be turned on while HDD (APA) Start Mode is on, and HDD (APA) can't be changed while HDD (GPT/MBR) is on. The IP fields apply only with Static. The SMB address is an IP or a NetBIOS name, by its address type.
- **OPL's lines.** Each line is `key=value`. OPL's reader takes everything before `=` as the key, spaces included (config.c `splitAssignment`), so `app_mode = 2` would be another key. OPL writes its files with CRLF. Keys it doesn't know stay in its set and are written back when it saves.
- **Network settings.** `conf_network.cfg` is read from the folder of the `conf_opl.cfg` that was found. When a card holds `conf_opl.cfg` but no `conf_network.cfg`, OPL looks on the stick and the hard disk again; if it finds a `conf_opl.cfg` there, it takes the network settings from that folder, and its later saves on the TV go to that device. Else it uses its defaults.
- **OPL's network never cuts Loadout off.** Loadout Bay takes its address from its own `loadout-bay.cfg`, never from OPL's files.
- **Field limits.** NetBIOS name up to 16 characters; Share, User and Password up to 31 each; Port up to 65353 in OPL's own dialog; addresses are four numbers from 0 to 255.
- **A new `OPL` folder on a card.** When OPL makes one, it writes `icon.sys` and `opl.icn` into it (util.c `checkMCFolder`), OPL's own `gfx/icon.sys` (964 bytes) and `gfx/opl.icn` (21,744 bytes). Without them, the PS2's browser shows the folder as broken data.

**The launchers' menus**

- **FreeMcBoot 1.8 to 1.966 and Free HDBoot** (G10): `name_OSDSYS_ITEM_<n> = <name>` and `path1_…` to `path3_OSDSYS_ITEM_<n>`, n from 1 to 100, shown in number order with gaps skipped. Keys are exact and case-sensitive, built with `%d`, so `name_OSDSYS_ITEM_01` and `Name_OSDSYS_ITEM_1` are not items. The menu shows only with `hacked_OSDSYS = 1`; the default is off. An item none of whose paths exists is hidden. FreeMcBoot 1.8 doesn't read `arg_OSDSYS_ITEM_<n>`, and 1.9x is closed source, so whether it does is unknown. No name limit was found; 79 characters is safe. Free HDBoot and FreeMcBoot use different icon maps, so items are never copied between their files. Free HDBoot 1.966 numbers its last three items 98 to 100, to keep them at the bottom. Their files also hold buttons (`LK_<Button>_E1..E3`, FreeMcBoot's mixed case), which this project leaves alone.
- **Where they read their file.** FreeMcBoot reads `mass:/FREEMCB.CNF` first, then `mc?:/SYS-CONF/FREEMCB.CNF` (1.8; unconfirmed for 1.9x). Free HDBoot reads `mass:/FREEHDB.CNF`, `hdd0:__sysconf/FMCB/FREEHDB.CNF`, then `mc0:` and `mc1:`'s `SYS-CONF/FREEHDB.CNF`, in that order (R3CONFIGURATOR's README; its loader is closed source, so unverified) (G7).
- **FunTuna** (G1) is FreeMcBoot 1.8's launcher with new file names: the same keys and limits, `hacked_OSDSYS`, and no hard-disk support. It reads `mass:/FUNTUNA.CNF`, then the boot card's `BOOT/FUNTUNA.CNF`, then the other card's. Its default file has items 1, 3 and 97 to 100.
- **OSDMenu** (G6): up to 200 items, names up to 79 characters. Items show in the order of their `name_` lines in the file; the number only ties a name to its paths and arguments. Any line starting `path` with the item's `_<n>` is a path, any number of them. Each argument is its own `arg_OSDSYS_ITEM_<n>` line, so a key repeats. A name starting `$!` is an inactive separator. `cdrom` items take `-nologo`, `-nogameid` and `-dkwdrv`. `OSDSYS_custom_menu = 0` turns the menu off (on by default). Its reader stops at the first line with no `=`. It reads XFROM, then the boot card, then the other card. On the hard disk it is HOSDMenu.
- **HOSDMenu on a PSBBN disk** (G4): PSBBN's installer deletes and rewrites every item of `__sysconf/osdmenu/OSDMENU.CNF` at each sync from the PC, and OSDMBR's buttons too.
- **PS2BBL** (G8) has no menu: one entry per button, upper-case `LK_<KEY>_E1..E3`, `AUTO` for no button. Other spellings and `E4` and up are ignored by PS2BBL. It reads the first file it finds, from its own folder down: `./CONFIG.INI`, the hard disk's, the stick's, card 2's, card 1's. Release 1.2.0 reads `mc?:/PS2BBL/CONFIG.INI`; builds since 2024-10 read `mc?:/SYS-CONF/PS2BBL.INI`. Its other keys (`OSDHISTORY_READ`, `LOAD_IRX_E#`, `SKIP_PS2LOGO`, `KEY_READ_WAIT_TIME`, `EJECT_TRAY`, `LOGO_DISPLAY`) stay byte for byte. **PS2BBL Extended** adds `NAME_<KEY>`, repeated `ARG_<KEY>_E#` lines and more entries per key. It reads a device's `PS2BBL/CONFIG.INI` only when it started from that device, so a stick file doesn't come before the card there.
- **Chains** (G5): on FreeMcTuna, UMCS and store cards, PS2BBL's AUTO entry starts a FreeMcBoot or an OSDMenu (folders `FMCBD-*`, `SYS_FMCBD-*`, `OSDMENU`, `SYS_OSDMENU`; files `osdmenu.elf`, `patcher.elf`), whose menu is the one the user sees.
- **Memory card emulators** (G9): with an SD2PSX or a MemCard PRO 2, Loadout Bay sees only the card image in use; other images keep their own menus.
- Menu files carry no version, so menu items only.

## The PS2 Setup page

### In the rail

- Name **"PS2 Setup"**, placed right after Apps (answer 10).
- Shortcuts: PS2 Setup **Ctrl+6**; Settings moves to Ctrl+7, Logs to Ctrl+8, About to Ctrl+9. `NavPage.Number`'s doc comment "1 to 8" becomes "1 to 9". Anything else that lists the shortcuts changes in the same commit: the README lists none today, and the CHANGELOG's lines that name Ctrl+5 and Ctrl+6 are put right.
- Rail tooltip, from NavPage: "PS2 Setup (Ctrl+6)".

### The frame (shared by every tab, now and later)

```
PS2 SETUP                                              FREE HDBOOT · OPL 1.2 BETA
[OPL's settings • | Start-up menu]                                 [Connect again]
┃ ✓ The PS2 starts with Free HDBoot
┃   Loadout Bay 0.12.0 at 192.168.77.2 · OPL 1.2 beta reads its settings from the hard disk
  ...tab content...
  ───────────────────────────────────────────────────────────────────────────────
  <tab's save bar>
```

- **Title**: "PS2 SETUP" (Text.PageTitle). **Summary** (PageSummary, upper case): the launchers whose menus were found, joined with " + ", then the OPL versions on the PS2: "FREE HDBOOT · OPL 1.2 BETA", "FREEMCBOOT + FREE HDBOOT · OPL 1.1 + 1.2 BETA", "PS2BBL · OPL 1.2 BETA". A part that isn't known is left out. Empty while not connected.
- **Command bar** (CommandBar). On the left, the **tabs** as a Segment group, as the About page's licence switch, with the same `Segments_OnPreviewKeyDown` arrows. On the right, **Connect / Connect again** (the Apps page's `ConnectLabel` rule: amber Connect before the first read, plain Connect again after it), and **Cancel** only while a read can be stopped. The tabs are hidden while the page shows an empty state.
- **Tabs**: "OPL's settings" and "Start-up menu" (answer 10). "Memory cards" and "Files" join later, in that order, each only once it is built: no greyed placeholders. A tab with unsaved edits shows an amber dot (AppAccent) after its name. The page remembers the last tab for the session and opens on OPL's settings the first time.
- **Status** (StatusPanel): one line for the page, and the last news of either tab (Appendix A).
- **Tab actions stay in the tab** (its toolbar and save bar), never in the command bar, so later tabs don't crowd it.
- **Putting Loadout Bay on the hard disk.** When the PS2 has no way yet to start Loadout Bay (see "Loadout Bay stays reachable"), Loadout Bay isn't in OPL's Apps tab on the hard disk, and the PS2 has a hard disk with OPL's partition, one muted line shows under the status with a plain button at its right (answer 8). The line is the Apps page's words for where Loadout Bay runs (its `BayRow` details), such as "Loadout Bay runs from the USB stick. Once it's on the hard disk, it starts from OPL's Apps tab without the stick, and Loadout keeps it up to date." The button is **"Put Loadout Bay on the hard disk…"**, or "Put Loadout Bay in OPL's Apps tab…" when it runs from another folder on the hard disk. It asks the Apps page's question (`AppsPage.PutOnHardDisk`) and runs the Apps page's flow, then the page reads again.

### Reading

- When the page opens and Loadout has connected this session, it reads by itself (the Apps page's `Opened` rule). F5 and Connect again read again.
- One read covers every tab: `CONSOLE_INFO`; the apps (`PsApps`, for names and for Add item…); a listing of both cards' roots for `OPL` folders; OPL's settings files where OPL may read them (both cards' `OPL/`, `mass0:/`, OPL's partition), each with `conf_network.cfg` beside it; the launchers' files, in each launcher's order (below); and whether each file has a `.bak` (a listing of its folder).
- If one tab's file fails to read, that tab shows its own error, and the other tab still works.
- The read needs a Loadout Bay with path commands for cards and the stick; an older one gets the P7 card.

### Edits stay on the PC until Save

- Each tab keeps its own changes when you switch tabs, and through the read that follows a save on the other tab. OPL's tab drops its changes, with F21's line, when a read finds OPL reading another settings file than the one they were made for; while that file's card or stick is out they stay for it (O13).
- **Leaving the page with unsaved edits asks first** (Appendix B, "Leave PS2 Setup?"). Leaving keeps the edits for when you come back. Closing Loadout with unsaved edits asks too, and drops them.
- Every Save reads the file again first and compares it with what was shown (O14, L12).
- Connect again with unsaved changes asks first (P11).

### Copies on this PC, and Restore

- **Before every save or restore, Loadout copies the file it replaces to this PC** (novice answer 2), in `Documents\PS2 Files\Settings`, beside project 4's `Deleted` folder. There is a folder per save, named by its date and time, and the PS2's place and folders below it: `Settings\2026-11-27 10.42.05\Memory card 1\OPL\conf_opl.cfg`, `Settings\2026-11-27 10.42.05\__sysconf\FMCB\FREEHDB.CNF`. Place names are project 4's ("Memory card 1", "USB stick", the partition's name). Each copy is a few KB and stays until the user deletes it.
- A record in `data\loadout.sqlite` notes each copy: its PS2 path, the time, size and SHA-256. It feeds Restore's list.
- **Restore previous settings…** and **Restore previous menu…** open a picker of versions (Appendix B). Its versions are newest first. The default is the backup on the PS2 from before the last save, "Before your last change, 27 Nov 2026, 10:42 · on the PS2" (" · on the PS2 and on this PC" when that save's copy is here too; "Before your last change · on the PS2" with no save on record), so one click does what it did before. The copies on this PC follow, one version per save: "As it was on 26 Nov 2026 at 18:03 · on this PC". Two versions dated in one minute read "Just before the change of 28 Nov 2026 at 20:23" and "Just after the change of 28 Nov 2026 at 20:23". A save one of whose copies was changed, deleted or can't be opened is left out whole, and the question counts it. Under the picker, "Restoring this version changes:" lists what the chosen version changes, 8 lines that scroll, with the link "Show this copy in its folder" (or "Open the folder of copies"). Restoring writes the chosen version over the file as a Confirm write. The file it replaces becomes the new `.bak` and gets its own copy on this PC, so you can switch back the same way.
- A version the refuse rule would refuse is listed disabled, with " · Loadout Bay could no longer be started". A version Loadout can't read every line of is listed disabled, with " · can't be read safely". A version that holds what the PS2 has now is listed disabled, " · the same as the file now" (" · the same as the files now"). (SetupRestore's constants; RestorePreview.Heading, ShownLines)
- Project 3's console ID isn't there yet when this is built, so copies are told apart by place and path only (Open for the owner).

### A save cut short

- Before a write, Loadout notes in `data\loadout.sqlite` the file, and the size and SHA-256 it is about to write. The note is cleared once the file is read back as written.
- When the connection is lost during a save, or the card comes out, the note stays. **At the next Connect, on any page**, Loadout reads that file. It counts as cut short when it is missing, or is the start of what was sent and no more, or can't be read every line of, while its `.bak` or `.part` is there.
- Then PS2 Setup shows Warn P12, "OPL's settings on memory card 1 weren't saved whole" / "The PS2 went off or the card came out while they were saved.", with the button **"Restore previous settings"** ("…menu" for a menu). It restores the `.bak` without the picker; a missing `.bak` falls back to the newest copy on this PC. Another page that connected says it in its status, with a link to PS2 Setup.
- The refuse rule doesn't block this restore, which brings back the PS2 as it was before the save.
- A file that reads back whole, or that OPL rewrote on the TV since (it reads as a whole, different file), clears the note.

## Tab: OPL's settings

### Sketch

```
  Settings file       conf_opl.cfg on memory card 1  (i)

  GAMES AND APPS
  BDM Start Mode            [ Off | Manual | Auto ]
                            Games on a USB stick or SD card.
  BDM Devices               [x] iLink    [ ] MX4SIO    [ ] HDD (GPT/MBR)
                            Where OPL also looks for games, besides USB.
▌ HDD (APA) Start Mode      [ Off | Manual |(Auto)]
                            Games and apps on the PS2's own hard disk.
  ETH Start Mode            [ Off | Manual | Auto ]
                            Games shared from a PC on your network.
  Applications Start Mode   [ ░░░ | Manual | Auto ]
                            OPL's Apps tab, where Loadout Bay is.
                            Loadout Bay could no longer be started: keep OPL's Apps on, or add Loadout Bay to Free HDBoot's menu first.   (only while Off is refused)
  Default Menu              [ BDM Games | ETH Games | HDD Games | Apps ]
                            The page OPL opens on.
  Remember Last Played Game [x] Selects the game you started last

  NETWORK SETTINGS                                              (only while ETH isn't Off)
  OPL's own address, for ETH Games only. Loadout Bay's address is in Settings.
  IP Address Type           [ Static | DHCP ]
  IP Address                [192].[168].[  0].[ 10]                       (Static only)
  ...
  SMB SERVER
  Address Type              [ IP | NetBIOS ]
  Address                   [192].[168].[  0].[  2]        or a name box with NetBIOS
  Port                      [  445]
  Share                     [PS2SMB          ]
  User                      [GUEST           ]
  Password                  [••••••          ]
  ───────────────────────────────────────────────────────────────────────────────
  Restore previous settings…      OPL uses these the next time it starts.   [Undo changes] [Save…]
```

- The layout is the Settings page's: SettingsHeading, SettingsRow, FieldLabel, SettingsNote, Segment, CheckBox. The label column is **220 px**, not 180, as "Remember Last Played Game" and "Applications Start Mode" need it; SettingsNote's left margin follows. The form scrolls (ScrollViewer); the save bar is docked under it and doesn't scroll.
- Each setting has OPL's TV label and one muted plain line under it (novice answer 1). The start modes' Segments carry tooltips in place of a group note: Off "OPL hides this menu.", Manual "OPL shows it; choose Start Device to start the device.", Auto "OPL starts the device when it starts."
- A changed row gets the rail's **amber bar** at its left edge, and loses it when its value is put back by hand.
- Other notes (SettingsNote, muted) appear only where they say something you need right then: a locked value, what Off does, a hidden setting, a refusal.

### Which file, and why that one

The tab finds the file as OPL does (the facts above), for the OPL a launcher starts:

1. The card OPL picks, by OPL's own rule. If its `OPL` folder holds `conf_opl.cfg`, that is the file.
2. Else the device that OPL is started from, by the menu item or button that starts it (`mass…` the stick, `hdd0:` the hard disk), if its file is there.
3. Else the stick's, else the hard disk's.
4. Else there is none yet (see "No settings file yet").

The tab edits the file read by the OPL a launcher's menu or button starts. With no launcher, or none that starts an OPL, it is the file OPL reads when started from the hard disk. When two OPLs read different files, the tab edits the one the hard disk's OPL reads, else the first a launcher starts, and names the other (below).

The **Settings file** row is one line that names the file, as the Apps page names places (`LauncherConfigs.Place`):

- "conf_opl.cfg on memory card 1" (or "memory card 2")
- "conf_opl.cfg on the hard disk, in OPL's partition" (`+OPL`), or "conf_opl.cfg on the hard disk, in OPL's folder" (`__common/OPL`)
- "conf_opl.cfg on the USB stick"

An **(i)** tip beside it gives the reason and the other copies:

- The reason. Card: "OPL reads it first." Hard disk or stick, when no card holds OPL's settings: "OPL reads it, as no memory card holds its settings." Where the start device decides (copies on both the stick and the hard disk, none on a card): "OPL reads it, as no memory card holds its settings and Free HDBoot starts OPL from the hard disk."
- The other copies, one line joined with "and": "OPL doesn't read the copy on the hard disk while this one is there." / "OPL doesn't read the copy on memory card 2: it looks only at memory card 1, which has an OPL folder."
- Rare, two OPLs that read different files: "OPL 1.1, which PS2BBL starts from the USB stick, reads the copy there instead."

Only warnings stay visible under the row, muted or in AppWarn: on the stick, "The settings are there while this USB stick is in the PS2." (the Apps page's StickNote); a file Loadout can't read safely (O9); an OPL Loadout doesn't know (below).

### The controls

Label = the TV's label (OPL 1.2's; 1.1's in the tooltip where it differs). Plain line = the muted line under it (words proposed here, for the UX review). Values = what is written.

| Label | Plain line | Key | Control | Values written |
|---|---|---|---|---|
| USB games · BDM Start Mode | "Games on a USB stick or SD card." | `usb_mode` | Segment Off / Manual / Auto | 0 / 1 / 2 |
| BDM Devices | "Where OPL also looks for games, besides USB." Tooltips: "iLink: a drive on the i.LINK port of early PS2s." / "MX4SIO: an SD card adapter in memory card slot 2." / "HDD (GPT/MBR): a hard disk inside the PS2 that a PC formatted." | `enable_ilink`, `enable_mx4sio`, `enable_bdm_hdd` | CheckBoxes "iLink", "MX4SIO", "HDD (GPT/MBR)"; the row shows only while BDM Start Mode isn't Off | 0 / 1 each |
| Hard disk games · HDD (APA) Start Mode (1.1: HDD Device Start Mode) | "Games and apps on the PS2's own hard disk." | `hdd_mode` | Segment | 0 / 1 / 2 |
| Network games · ETH Start Mode (1.1: ETH Device Start Mode) | "Games shared from a PC on your network." | `eth_mode` | Segment | 0 / 1 / 2 |
| Apps · Applications Start Mode | "OPL's Apps tab, where Loadout Bay is." while Loadout Bay is in OPL's Apps, else "OPL's Apps tab." | `app_mode` | Segment | 0 / 1 / 2 |
| Default Menu | "The page OPL opens on." | `default_device` | Segment BDM Games / ETH Games / HDD Games / Apps, in OPL's order | BDM Games 0 and Apps 7 for every OPL (an older one turns 7 into Apps); ETH Games and HDD Games by OPL build: from Beta-2109 (master's merge of 2024-08-15) 5 / 6, before 1 / 2. Read back, 1 to 4 in a newer build mean BDM Games, 3 in an older one Apps |
| Remember Last Played Game | (the CheckBox's own text) | `remember_last` | CheckBox "Selects the game you started last" | 0 / 1 |
| IP Address Type | "DHCP: your router gives the PS2 its address." | `ps2_ip_use_dhcp` (conf_network.cfg) | Segment Static / DHCP | 0 / 1 |
| IP Address, Mask, Gateway, DNS Server | one line under the four: "The PS2's address on your network, for OPL." | `ps2_ip_addr`, `ps2_netmask`, `ps2_gateway`, `ps2_dns` | address box: four 0–255 number boxes, "." or a full paste moves through them; rows only with Static | `a.b.c.d` |
| Address Type (under SMB SERVER) | "How OPL finds the PC: by its address or by its name." | `smb_share_use_nbns` | Segment IP / NetBIOS | 0 / 1 |
| Address | "The PC that shares the games." | `smb_ip` or `smb_share_nb_addr` | address box with IP; text box with NetBIOS (16 at most: letters, digits, `-`) | `a.b.c.d` / name |
| Port | "445, unless the PC uses another." | `smb_port` | number box, digits only, 1–65353 | number |
| Share | "Empty: OPL lists the PC's shares." | `smb_share` | text, 31 at most, printable ASCII | text |
| User | "A user on that PC." | `smb_user` | text, 31 at most | text |
| Password | "Empty for a guest login." | `smb_pass` | PasswordBox, 31 at most | text |

The start modes' labels lead with plain words, OPL's name muted on a second line (screen readers "USB games (BDM Start Mode)") (OplForm.PlainLabel, Named).

Under GAMES AND APPS one muted line: "Off: OPL doesn't look there. Manual: OPL looks when you open that page. Auto: OPL looks as soon as it starts." (OplTabViewModel.ModesLine); the Segment tooltips stay.

### Rules that keep every value valid

Each the way OPL itself does it:

- **Locked by the file's place.** With the file on the hard disk, HDD (APA) Start Mode shows Auto, disabled, with the note "Stays on Auto: OPL reads this settings file from the hard disk, so it must look there as soon as it starts." With the file on the USB stick, BDM Start Mode does the same, with "Stays on Auto: OPL reads this settings file from the USB stick, so it must look there as soon as it starts." A locked value is never written. The lock follows the file a save will make, too.
- **One hard disk mode at a time.** While HDD (APA) Start Mode isn't Off, the HDD (GPT/MBR) box is disabled, with the tooltip "Turn HDD (APA) Start Mode off first: OPL uses one hard disk mode at a time." While HDD (GPT/MBR) is on, the HDD (APA) segment is disabled, with "Turn off HDD (GPT/MBR) first: OPL uses one hard disk mode at a time."
- **Loadout Bay's way, at the control.** When Off for Applications Start Mode, or for HDD (APA) Start Mode, would leave no way to start Loadout Bay (see "Loadout Bay stays reachable"), that Off is disabled. The refusal line shows in its tooltip and beside it, in AppWarn under the row, only while it applies.
- **Default Menu** greys out each menu whose start mode is Off (tooltip "OPL's HDD Games page needs Hard disk games (HDD (APA) Start Mode) on."). Turning off the menu that is the Default Menu moves the Default Menu to the first menu still on, in OPL's order, marked changed, with the note "Default Menu is now Apps, as HDD Games is off." With every mode Off it stays as it is.
- **Notes for Off**, only while that value is chosen:
  - HDD (APA): "OPL won't list the games and apps on the hard disk." (", Loadout Bay's among them" before the period only while Loadout Bay is in OPL's Apps)
  - Applications: "OPL won't show its Apps tab."
  - ETH: NETWORK SETTINGS hides, and in its place: "OPL uses its network settings only for ETH Games, so they stay as they are."
- **Typing.** Addresses hold only four numbers from 0 to 255. Ports take only digits. Text boxes refuse characters outside printable ASCII, since these values must be exact. An address box left half empty puts its note in amber, "Type four numbers, such as 192.168.0.10.", and Save stays off only for that reason.

### Settings an OPL on the PS2 doesn't know

Which OPLs are on the PS2: each app in OPL's `APPS` that is an OPL, known by the version inside its ELF, which Loadout unpacks (`v1.1.0`; a master beta `v1.2.0-Beta-<revision>-<7 hex>`; a release from 1.2.0), under any name (one added with Add an app → From a file… too); else by its SHA-256 (1.1; a beta by its download's day, a feature only where the file's own strings `enable_bdm_hdd`/`BdmIndex` agree); then launch targets outside `APPS` whose name is OPL's. A daily or fork build, a revision master never built, strings that disagree with the version, an OPL known only by its name, and a copy of an OPL fork Loadout follows count as one Loadout doesn't know. (OplVersion.Of, OplBuilds.Of)

- **HDD (GPT/MBR)** hides when any OPL on the PS2 is 1.1, a 1.2 beta before Beta-2194 (built before 2024-12-27), or an OPL Loadout doesn't know. Its note, at the end of GAMES AND APPS: "OPL 1.1 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is." For an unknown OPL: "An OPL that Loadout doesn't know may not have HDD (GPT/MBR), so Loadout leaves it as it is."
- **Default Menu** offers only BDM Games and Apps when the OPLs on the PS2 number it differently, or when one is unknown. Its note names an OPL of each numbering: "OPL 1.1 and OPL 1.2 beta 2271 number ETH Games and HDD Games differently, so only these two can be chosen for both." (OplForm.NumberingNote) When the current value is one of the other two, it shows as the newest OPL reads it, and stays as written unless changed.
- **An OPL Loadout doesn't know**: one note under the Settings file row: "An OPL that Loadout doesn't know is on the PS2, so only the settings every OPL has are shown." "Every OPL" means OPL 1.1.0 and later, the OPLs Loadout installs.
- Labels follow the newest OPL on the PS2; with 1.1 alone, 1.1's labels.
- A hidden setting is never written: its line stays as it is.

### Network and SMB

- NETWORK SETTINGS shows only while ETH Start Mode isn't Off. Its first line, muted, says whose settings these are: "OPL's own address, for ETH Games only. Loadout Bay's address is in Settings."
- The values shown are the ones OPL would read: `conf_network.cfg` beside the settings file; else, for a file on a card, the one OPL finds when it looks again (the facts above); else OPL's defaults.
- **A changed network setting edits the `conf_network.cfg` OPL reads now, wherever it is** (answer 12): beside the settings file, or on the device OPL takes it from. Only when OPL reads none, and none exists anywhere OPL looks, is one made beside `conf_opl.cfg`, holding only the keys shown here.
- When OPL takes them from another device, a note under the heading names it: "OPL takes these from conf_network.cfg on the hard disk, as none is beside conf_opl.cfg. Save changes them there." When OPL reads none: "OPL uses its own network defaults, shown here. Save adds conf_network.cfg beside conf_opl.cfg." (O4).
- `conf_network.cfg` is written only when a network value changes, and `conf_opl.cfg` only when one of its values changes. Each keeps its own `.bak` and its own copy on this PC.
- The password never goes into Loadout's log, a question or a status. The question says "Password: changed".

### No settings file yet

The new-file rule (answer 7, "Hard disk, else the stick"):

- **With a hard disk and OPL's partition**: `conf_opl.cfg` in OPL's partition (`+OPL/conf_opl.cfg`, or `__common/OPL/conf_opl.cfg`). OPL reads it whether it starts from the hard disk or the stick, when no card holds its settings. HDD (APA) Start Mode then shows locked on Auto.
- **Without one** (slims): on the USB stick OPL starts from, at the stick's root (`mass0:/conf_opl.cfg`), where OPL looks. "The stick OPL starts from" means a launcher starts an OPL from the stick. BDM Start Mode then shows locked on Auto.
- **Else on a memory card, with OPL's icon.** In the `OPL` folder of the card OPL picks by its own rule: card 2 when only card 2 has an `OPL` folder, or when card 1 isn't in the PS2; else card 1. Whenever a save or a restore writes into a card's OPL folder that lacks them, it writes OPL's own `opl.icn` and then `icon.sys` there first (icon first, so a card that fills up never holds an icon.sys without its icon), so the PS2's browser shows it properly. Loadout never replaces an `icon.sys` or `opl.icn` that is there.
- A hard disk without OPL's partition counts as no hard disk here: Loadout Bay never makes partitions.

States: the Settings file row reads "None yet", with a note by place (O2). The controls show OPL's defaults, every one editable but the locked one. Save is amber only with a change. With no hard disk, no stick OPL starts from and no card, Save stays off with O3's line.

**Choose another place…** (power users). While OPL has no settings file anywhere it looks, the tab isn't waiting for a card that is out, and two places or more can take one, O2's note ends with the link "Choose another place…". It opens "Where should OPL's settings go?" (Appendix B). The place chosen is one change; Undo changes puts Loadout's own back. The new file, its folder and OPL's icon on a card, the lock, O2's note, the tip and conf_network.cfg follow it. The values the tab shows stay as they are: one OPL's default there differs from is a change Save names (Hard disk games stays Auto leaving the hard disk). A place is never offered while OPL reads a file anywhere, so an existing file is never moved and a new one never changes which file OPL reads. A read after which the place is no longer offered, or OPL reads a file, drops the changes with F21's line.

### What a save writes

- Loadout changes only the lines of the settings changed, each as `key=value` with no spaces, in the file's own line ending. A key missing from the file is added at its end. Every other line stays byte for byte. (OPL's own next save on the TV rewrites the file in its order anyway.)
- A new file holds only the settings shown, each as OPL would write it, with CRLF. Every other setting keeps OPL's own default.
- Text is Latin-1, as `LauncherConfigs` reads and writes.
- The writes: first the copy on this PC, then `PATH_WRITE`/`PATH_COMMIT` with the confirmed mark, after the question. Loadout Bay keeps the old file as `.bak`. A new card folder is `PATH_MKDIR`, then `opl.icn`, then `icon.sys`, then `conf_opl.cfg`.

### Save

- Save bar: at its left, the plain button **"Restore previous settings…"** (below; on a page that also shows P12's button, it names the file's place: "Restore previous settings (hard disk)…"); then the muted line "OPL uses these the next time it starts."; at its right, **"Undo changes"** (plain) and **"Save…"**. When Save is off for a reason no single control can show (O3, a half-filled address box), the reason replaces the muted line in **AppWarn**.
- Save is PrimaryButton (amber) while there are changes it may save, and disabled with none. Undo changes puts every value back as read, and is disabled with no changes. Ctrl+S is Save….
- **The question** (Appendix B), "Save OPL's settings?", has one item per change, such as "Applications Start Mode: Manual → Auto".
  - It is a **Question with Save as the default** for ordinary changes.
  - It is a **Warn with Cancel as the default** when a save turns HDD (APA), BDM or Applications Start Mode to Off. Cancel is the default whenever a change hides, erases or rewrites what the PS2 starts with. That item names what is lost: "Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the games and apps on the hard disk" (", Loadout Bay's among them" after it only while Loadout Bay is in OPL's Apps), "USB games (BDM Start Mode): Auto → Off · OPL won't list the games on USB drives", "Apps (Applications Start Mode): Manual → Off · OPL won't show its Apps tab". When Installed Games has counted the hard disk's games this session, the number goes in: "the 57 games and the apps on the hard disk".
- Saving, saved, and every way a save can fail: O11 to O17. There is no Cancel once a write runs.
- After a save, the page reads again on a new connection, so Loadout Bay's setup is fresh. The other tab's unsaved edits stay.

### Restore previous settings…

- Shown while the settings file or the `conf_network.cfg` OPL reads has a `.bak`, or a copy on this PC (answer 9, novice answer 2). Enabled with unsaved changes too; its question then says "Your unsaved changes on this page are dropped too." (Restore previous menu… stays disabled with unsaved changes.)
- It opens the version picker (Appendix B). A version is one save: when that save wrote both files, both go back together. A file without a version to go back to stays as it is. A version whose conf_opl.cfg turns USB games, Hard disk games or Apps Off shows its note under the picker, and the question is then a Warn with Cancel the default, with the line "A start mode turned off hides its games or apps in OPL until you turn it on again." (OplTexts.RestoreOff, OffRisk)
- Versions the refuse rule refuses, or that Loadout can't read safely (not `key=value` text, or too big), are listed disabled with the reason.
- Done: O18.

## Tab: Start-up menu

### Which menus

- **The files the PS2's launchers read**, in each launcher's own order (Task 2c finds them all):
  - FreeMcBoot: `mass:/FREEMCB.CNF`, then `mc?:/SYS-CONF/FREEMCB.CNF`.
  - Free HDBoot: `mass:/FREEHDB.CNF`, then `hdd0:__sysconf/FMCB/FREEHDB.CNF`, then card 1's and card 2's `SYS-CONF/FREEHDB.CNF` (G7).
  - FunTuna: `mass:/FUNTUNA.CNF`, then both cards' `BOOT/FUNTUNA.CNF` (G1).
  - OSDMenu: both cards' `SYS-CONF/OSDMENU.CNF`; HOSDMenu: `hdd0:__sysconf/osdmenu/OSDMENU.CNF`.
  - PS2BBL: as `LauncherConfigs.Ps2bblRank`, with 1.2.0's `mc?:/PS2BBL/CONFIG.INI` at the same rank as `mc?:/SYS-CONF/PS2BBL.INI` (G8). When PS2BBL Extended's keys are present, the stick's file doesn't rank above the card's.
- **A launcher whose order is known** shows the file it reads first. When that is on the stick, the next one shows too, as "· used when the USB stick is out". A file below those is never read and isn't shown.
- **A launcher whose read file Loadout can't tell** (FreeMcBoot on the stick and a card; FunTuna's or OSDMenu's two cards; PS2BBL's `BOOT/CONFIG.INI` and the next file; PS2BBL 1.2.0's two card files): **Save writes both** (novice answer 11). They show as one menu, "FreeMcBoot's menu, on the USB stick and memory card 1", with one question, and each file keeps its own `.bak` and copy on this PC. This works when the files had the same items before. When they differ, they show apart, each saved alone, with the muted note "These two files have different items, so Loadout changes them one at a time." ("These files have different items, so Loadout changes them one at a time." for three).
- **With more than one menu**, a **"Menu"** row with a ComboBox shows above the heading: "Free HDBoot's menu, on the hard disk", "FreeMcBoot's menu, on memory card 1", "PS2BBL's buttons, on the USB stick". The one the PS2 shows at start-up, when Loadout can tell, ends with " · shown at start-up" and is selected first. An entry with unsaved changes ends with " · 2 changes". One menu shows at a time; its changes stay while you look at another. **Save writes the menu shown.**
- **Names**: "Free HDBoot's menu", "FreeMcBoot's menu", "FunTuna's menu", "OSDMenu's menu" (on a card), "HOSDMenu's menu" (on the hard disk), "PS2BBL's buttons".
- A file on the stick adds the muted note: "The menu is there while this USB stick is in the PS2."
- A menu on a card has, in its heading's (i) tip, "With an SD2PSX or MemCard PRO 2, this is the card image in use now; other images keep their own menus." (G9).

### The list (a menu: Free HDBoot, FreeMcBoot, FunTuna, OSDMenu)

```
  Menu                [Free HDBoot's menu, on the hard disk · shown at start-up ▾]   (only with several)
  FREE HDBOOT'S MENU  (i)
  FREEHDB.CNF on the hard disk. Only its menu items change here.
    NAME                       STARTS
    Open PS2 Loader            Open PS2 Loader, on the hard disk
    wLaunchELF                 wLaunchELF, on the hard disk
  ▌ Loadout Bay                Loadout Bay, on the hard disk
    HDLGameInstaller           HDLGameInstaller, on the hard disk
    Browser                    The PS2's own menu
    BOOT                       BOOT.ELF on either memory card, or BOOT.ELF on the USB stick
  [Add item…] [Rename…] [Move up] [Move down] [Remove]
  ───────────────────────────────────────────────────────────────────────────────
  Restore previous menu…   1 change · Free HDBoot shows the menu the next time the PS2 starts.   [Undo changes] [Save…]
```

- A ListView (the Apps page's GridView look, single selection), two columns, NAME and STARTS. No number column.
- **The order** is the one the launcher shows: by number for FreeMcBoot, Free HDBoot and FunTuna; by the file's line order for OSDMenu and HOSDMenu.
- **STARTS in plain words**, from the item's first path, with the other paths after ", or …", muted. An item's tooltip shows its paths as written, muted and read-only.
  - An app the Apps page lists: its title and place, "wLaunchELF, on the hard disk" (the Apps page's `AppName`, so the launcher's OPL reads "Open PS2 Loader").
  - Any other file: its name and place, "BOOT.ELF on memory card 1".
  - Places (G11; `LauncherConfigs.Place` learns each): `mc?:` "on either memory card"; `mmce?:` "on a memory card emulator's SD card"; `ata:` "on the hard disk's exFAT part"; `mx4sio:` and PS2BBL's `massX:` "on the SD card in slot 2"; `usb:` "on the USB stick"; `xfrom:` "in the PSX's own memory"; `hdd1:` "on the second hard disk".
  - Values with a meaning of their own: `OSDSYS`, `$OSDSYS` "The PS2's own menu"; `$CDVD`, `cdrom` "The disc in the drive" (`cdrom` with `-nologo` adds ", without the PS2 logo"; other arguments show as written); `$CDVD_NO_PS2LOGO` "The disc in the drive, without the PS2 logo"; `FASTBOOT` "The disc in the drive, at once"; `dvd` "The DVD player"; `$CREDITS` "FreeMcBoot's credits"; `$HDDCHECKER` "The hard disk check"; `POWEROFF` "Turns the PS2 off"; `$PSBBN` "PSBBN"; `$HOSDSYS` "The hard disk's own menu"; `$XOSD` "The PSX's own menu"; `rom0:…` "A program in the PS2's own memory"; `$RUNKELF:<path>` as its path. Any other value shows as written, muted. (Words proposed; the builder checks each value's meaning.)
  - A launcher's program (a PS2BBL entry that starts FreeMcBoot or OSDMenu): "FreeMcBoot, which shows its menu" (G5).
  - An item whose paths aren't there, where Loadout can tell, gets a muted " · missing". For FreeMcBoot, Free HDBoot and FunTuna, which hide such an item, it reads " · missing: FreeMcBoot doesn't show it".
  - OSDMenu's separators (a name starting `$!`) show as a muted rule with the name, and no STARTS.
- The line under the heading: "FREEHDB.CNF on the hard disk. Only its menu items change here."
- **A menu switched off in its launcher's settings** (`hacked_OSDSYS` not 1; `OSDSYS_custom_menu = 0`): a muted line under the heading, "Free HDBoot's menu is switched off in its settings, so the PS2 doesn't show it. Loadout leaves that setting as it is." The items can still be changed. They don't count as ways to start Loadout Bay.

### Editing

- **Toolbar** under the list, plain buttons, disabled (not hidden) when they don't apply, so they don't jump:
  - **"_Add item…"**: the dialog in Appendix B. The new item goes above the items Free HDBoot numbers 98 to 100, which stay at the bottom (at the end in every other menu), and is selected. Disabled when the menu is full, with the tooltip "Free HDBoot's menu holds 100 items at most." (OSDMenu: 200.)
  - **"Re_name…"**: the dialog in Appendix B.
  - **"Move _up"** and **"Move _down"**: disabled at the ends.
  - **"_Remove"**: no question. The item leaves the list; Undo changes, or Cancel on Save's question, brings it back. **Disabled on the row that is the last way to start Loadout Bay**, with the refusal line in its tooltip and beside the toolbar, muted, while that row is selected.
- Changed and new rows get the amber bar. Removed rows leave the list, and the save bar counts them ("3 changes").
- **Add item… offers** (novice answer 3):
  - The Apps page's apps on the hard disk, Loadout Bay first when this menu doesn't start it (only while it is on the hard disk, as `BayEntryPath` requires), each with " (already in the menu)" when it is there already. The item's path is the launcher's form of the app's file, as `BayEntryPath` writes Loadout Bay's: `hdd0:+OPL:pfs:/APPS/<folder>/<file>`, or `…:pfs:/OPL/APPS/…` in `__common`. A menu whose launcher is on a card or the stick takes an app on the hard disk only when its settings already start something from the hard disk, the proof `AddBayEntry` asks for; FunTuna never does (it has no hard-disk support). Otherwise the hard disk's apps are left out, with the note "FreeMcBoot on memory card 1 starts nothing from the hard disk, so Loadout can't be sure it could start these apps."
  - "The PS2's own menu" and "The disc in the drive", each with the value this launcher's own default file uses.
  - Any item an older version of this menu had and this one doesn't, from the copies on this PC, as "Browser · in the menu until 26 Nov 2026". It comes back with its name and all its paths; its `arg_` lines come back only in an OSDMenu file. Older versions of a Free HDBoot file never give items to a FreeMcBoot file, nor the other way.
  - **"Another program on the PS2…"**, last, never the one it opens on: its button reads "_Next…" and its note, under Starts, "Then type where it is on the PS2. A program on this PC goes onto the PS2 from Apps first.", whose "Apps" is a link that closes the dialog and opens the Apps page; the paths dialog (Appendix B) then gives the new item's one to three paths. PS2BBL's Add… offers it too.
- Add item… and Add… refuse a program that would pass the 512 files Loadout Bay's guard keeps track of (PA7), at the choice and again at Save: the Start-up menu tab's Save stays off, with PA7 at Save as a warning, while the menu's added items, with what the PS2 has as read now, would pass it (another menu's save or the Apps page may have added files since; an item that was in the menu counts until the read after a save, so removing one doesn't turn Save on). Save itself then asks Loadout Bay for CONSOLE_INFO again, on its own connection, and counts the values the files it writes add with the same count, for every file but OPL's settings, by its name (so also the restore after a save cut short of a file the cut left missing, which CONSOLE_INFO doesn't name): past 512 it writes nothing and says PA7 at Save and "Nothing changed." (a restore of a menu, PA7 at a restore); a Loadout Bay that says `ConfigUnparsed` then (as it also does when the files its guard keeps don't fit its answer) can't be counted against, so a menu's file isn't written and the tab says "Loadout couldn't read the settings your PS2 starts with now, so it leaves them as they are. Nothing changed."; and a Loadout Bay that doesn't answer fails the save as one that can't be reached, so a read that failed after another menu's save, or Loadout Bay's item the Apps page put in another file, can't lead past it. A file in a place the guard never changes (`mc?:/B?DATA-SYSTEM/…`) isn't counted, as Loadout Bay leaves it out.
- **Names** (both dialogs) are fitted as you type or paste, as project 4 fits file names: a letter with an accent becomes its plain letter (é → e), any other character outside printable ASCII goes, and a name longer than 79 characters is cut. A muted note under the box says what changed: "Changed for the PS2's menu: é → e." Only one thing is refused, a name starting with "$": "A name can't start with $, which the launcher reads as a command." An empty name keeps the button off, with no error line.

### PS2BBL's buttons

```
  PS2BBL'S BUTTONS  (i)
  CONFIG.INI on memory card 1. PS2BBL starts these when you hold a button
  while the PS2 starts. Only these change here.
    HOLD                       STARTS
    No button                  FreeMcBoot, which shows its menu
    L2                         Loadout Bay, on the hard disk
    R1                         wLaunchELF on the USB stick
  [Add…] [Change button…] [Remove]
```

- Rows are the buttons that have an entry, in this order: No button (`AUTO`), Select, Start, L1, L2, L3, R1, R2, R3, Up, Down, Left, Right, Triangle, Circle, Cross, Square. "No button" has the tooltip "Starts by itself when you hold no button."
- PS2BBL has no names, and its order isn't a menu, so: **"_Add…"** (a free button and what it starts: the same choices as Add item…), **"_Change button…"** (moves the entry, with all its lines, to a free button), **"_Remove"**. No Rename, no Move. Add… is disabled when every button is taken ("Every button starts something already.").
- E2 and up show in STARTS after ", or …", and move or go with their button. Loadout never edits them on their own. With PS2BBL Extended, a button's `NAME_<KEY>` shows as STARTS (its program in the tooltip), and its `NAME_` and `ARG_` lines move and go with it.
- **No button must start something** (novice answer 4). Removing the No button entry, or moving it to another button, is refused unless another app gets No button in the same save. Save stays off, with the line "Something must start when no button is held: give No button another app first."
- **No button that starts a launcher** (G5): removing it or moving it asks first (Appendix B), as it hides the menu the user sees at start-up.
- Save bar line: "PS2BBL uses them the next time the PS2 starts."

### Loadout Bay's own item

An ordinary row. It can be renamed and moved. Removing it is refused only when it is the last way to start Loadout Bay. It is added like any app (Add item… lists it first), so the Apps page's "add Loadout Bay to the menu" and this tab write the same lines.

### Menus Loadout leaves as they are

- **No launcher Loadout knows** (answer 5): the tab changes nothing, with L2's card: "Loadout doesn't know how this PS2 starts its programs" / "So it leaves its start-up as it is. If your PS2 starts from a memory card or a USB stick, put it in and Connect again."
- **HOSDMenu's menu on a PSBBN disk** (an APA-Jail mark and HOSDMenu found; G4): shown read-only, with the line under the heading "PSBBN's installer rebuilds this menu each time you sync from the PC, so Loadout leaves it as it is." The Apps page's "add Loadout Bay to the menu" leaves it out the same way.
- PSBBN's start-up (`osdmbr`): L3.
- **A file Loadout can't read every line of** (answer 5, "known but unparsed file"): the items it could read are shown, the toolbar and Save are disabled, and the line under the heading turns AppWarn: "Loadout can't read every line of FREEHDB.CNF, so it changes nothing in Free HDBoot's menu." (L5). "Every line" is a strict parse, by each launcher's rules, kept in step with Loadout Bay's `launchers.c`:
  - Each line is blank, a comment, or `key = value`. For OSDMenu, the key is letters, digits and `_` (its reader stops at a bad line).
  - FreeMcBoot, Free HDBoot and FunTuna: item keys in their exact spelling, numbered 1 to 100, `path1` to `path3`.
  - OSDMenu: numbers 1 to 200, any `path` lines, repeated `arg_` lines.
  - PS2BBL: button keys in its exact spelling, upper case, E1 to E3 (with Extended's keys when present). A key that looks like a button key in any other spelling makes the file unreadable here.
- **When Loadout Bay couldn't read the launchers' settings** (`CONSOLE_INFO`'s `ConfigUnparsed`), every menu is shown the same way, read-only, with `LauncherConfigs.PlanAsync`'s words: "Loadout couldn't read Free HDBoot's settings, so it leaves them as they are." (or "…the settings your PS2 starts with…" with several launchers).
- A multi-install card (L6) and a place the guard never changes (L7) are read-only the same way, with their lines.
- An empty menu: the list's empty text "Free HDBoot's menu has no items. Add one." (L8).

### What a save writes

- A save changes only what changed. A rename changes the item's name line. A removal takes out every line of the item. An added item takes, in FreeMcBoot's, Free HDBoot's and FunTuna's files, the number after the highest below 98, so it shows above items 98 to 100; in OSDMenu's and HOSDMenu's the one after the highest up to 200, else the first free. Its lines go at the file's end. (MenuFile.NewNumber, Add)
- When the order changed, or no number is left below 98 (97 and 98 taken), the items are numbered 1 to N in the list's order and written as one block where the first item was. That suits both FreeMcBoot (number order) and OSDMenu (line order).
- Every key that ends in `_OSDSYS_ITEM_<n>` belongs to item n and goes with it: its name, all its `path` lines, and its `arg_` lines, repeated ones in their order. Each item keeps all of its paths. Loadout never writes a new `arg_` line into a FreeMcBoot, Free HDBoot or FunTuna file.
- A new value never holds a `?`, and every value Loadout writes is one Loadout Bay's guard reads, checked by Core's twins of `guard_from_launcher` and `guard_never_place` against the shared table `ps2/tests/fixtures/GUARD-VALUES.txt`; an older item whose `?` is in a place the guard never changes (`mc?:/B?DATA-SYSTEM/…`) is offered and kept.
- Item lines are written as `key = value`, as `LauncherConfigs.AddBayEntry` writes them, in each launcher's exact key spelling and the file's own line ending. Every line that isn't an item's (the launcher's other options, its `LK_…` buttons, comments) stays byte for byte and in its place.
- A change that would leave a file with nothing in it is refused at Save (L18), as Loadout Bay doesn't write an empty file.
- PS2BBL: only the lines of the buttons changed. A moved entry keeps all its lines under the new button.
- After the edit, Loadout reads the new text back with its own strict parser. A text it can't read every line of is never sent.
- The writes: the copy on this PC first, then a Confirm write with `.bak`, after the question. "Save writes both" sends each file in turn. The page then reads again on a new connection, so Loadout Bay's guard knows the new menu's programs; the other tab's unsaved edits stay.

### Save

- Save bar: at its left, the plain button **"Restore previous menu…"**; then "Free HDBoot shows the menu the next time the PS2 starts." With changes: "2 changes · Free HDBoot shows the menu the next time the PS2 starts." At its right, "Undo changes" and "Save…" (amber while there is something to save). Ctrl+S is Save….
- A refusal no single control can show (PS2BBL's No button) replaces the line in AppWarn. When the PS2 has no way yet to start Loadout Bay and it is on the hard disk, the line says, muted: "Loadout Bay isn't in a start-up menu: Add item… can put it there." When the changes leave no menu item that starts OPL, it says, muted: "After this, no menu item starts OPL."
- The question is a **Warn** with **Cancel as the default**, as for the launcher changes on the Apps page, since this is the file the PS2 starts with (Appendix B). A removal names what it takes away where that matters: "Removed: Open PS2 Loader · no menu item starts OPL after this".
- Saving, saved, and the ways a save can fail: L10 to L13. When the file changed on the PS2 since the read, nothing is saved: items renumbered by someone else, or by R3CONFIGURATOR on the TV, can't be merged safely (L12).

### Restore previous menu…

- Shown while the menu's file has a `.bak` or a copy on this PC. Disabled while this menu has unsaved changes, with "Save or undo your changes first."
- It opens the version picker (Appendix B, a Warn). With "Save writes both", a version restores both files.
- Versions the refuse rule refuses, or that fail the strict parse, are listed disabled with the reason. A `.bak` made when the Apps page added Loadout Bay's item is the menu without it, so this case is real.
- Done: L14.

## Loadout Bay stays reachable

The owner's rule, as refined (answers 4 and 8): **only a change that takes away the last existing way to start Loadout Bay is refused.** With no way yet, as when Loadout Bay runs only from the first-install stick, changes work, and the page offers "Put Loadout Bay on the hard disk…".

**The ways to start Loadout Bay**, worked out by Core for the PS2 as read, and for the PS2 as it would be after the change:

- **(a) Its own item or button.** In a file a launcher reads, a menu item or a PS2BBL button whose paths name a copy of Loadout Bay: its file in OPL's `APPS/Loadout-Bay` on the hard disk, while Loadout sees it there, or the file the running Loadout Bay started from (`BayPath`). A FreeMcBoot or Free HDBoot button (`LK_…`) that starts it counts too, though the page doesn't show those.
- **(b) OPL's Apps tab.** A menu item or button, in a file a launcher reads, that starts an OPL, while the settings file that OPL reads has Applications Start Mode not Off and HDD (APA) Start Mode not Off (locked Auto when the file is on the hard disk), and Loadout Bay is in OPL's Apps folder on the hard disk. With no settings file, OPL's defaults are Off, so no way.
- **When Loadout can't see the start-up** (no launcher it knows, or `ConfigUnparsed`): OPL's Apps tab counts as the way whenever its settings file has both modes on and Loadout Bay is in OPL's Apps folder. So turning Applications or HDD (APA) Start Mode off is refused there.
- **A launcher whose file Loadout can't be sure of**: its item counts only when every one of its candidate files has it.
- **A menu switched off** in its launcher's settings counts for nothing.
- **A chained launcher** (a FreeMcBoot or OSDMenu that a PS2BBL entry starts; G5) counts its items only while a PS2BBL button that starts it remains.

**The rule.** A save or a restore is refused when the PS2 has at least one way now and would have none after. Each tab is judged against what the PS2 has: the other tab's unsaved edits don't count, so saving both tabs one after the other can't get past the rule. The PS2 is judged as a whole: removing Loadout Bay's item from FreeMcBoot's menu is allowed while Free HDBoot's menu still has one. Restoring after a save cut short is never refused.

**Where it shows.** At the control, as project 4 does: the Off segment (OPL's tab) or Remove (Start-up menu tab) is disabled, with the line in its tooltip and beside it while it applies. In the version picker, a refused version is disabled with the reason. The save bar shows only what a single control can't. The Start-up menu tab's Save also stays off, with PA7 at Save, while the menu's added items would pass the 512 files Loadout Bay's guard keeps track of on the PS2 as read now (I1), and Save counts again on the PS2 as it is then.

**The line** (its prefix the same everywhere):

- Start-up menu tab (the owner's line): "Loadout Bay could no longer be started: keep its menu item or OPL's."
- PS2BBL: "Loadout Bay could no longer be started: keep its button or OPL's."
- OPL's settings tab:
  - "Loadout Bay could no longer be started: keep OPL's Apps on, or add Loadout Bay to Free HDBoot's menu first."
  - "Loadout Bay could no longer be started: keep HDD (APA) on, or add Loadout Bay to Free HDBoot's menu first."
  - With several launchers, "…to a start-up menu first." Where no item can be added (`BayEntryState.CantAdd`), each line ends after "on".

**No way yet.** Changes work. The Start-up menu tab's save bar says once, muted: "Loadout Bay isn't in a start-up menu: Add item… can put it there." OPL's tab says, muted, while Applications Start Mode is Off: "OPL's Apps tab lists Loadout Bay once Applications Start Mode is on." (with "…and HDD (APA) Start Mode are on." when both are Off). When Loadout Bay isn't in OPL's Apps tab on the hard disk, the frame offers "Put Loadout Bay on the hard disk…" (above).

## Without a hard disk (slim consoles)

Loadout Bay starts without a hard disk. In `ps2/src/main.c` the disk's drivers load after the network's (DEV9, `netman`, `smap`), and when they fail, the disk is left out (`ui_set_disk(0)`) and Loadout Bay runs on. A slim's built-in network port is the same chip behind DEV9, so a slim can run Loadout Bay from a USB stick or a card. That is untested on a real slim.

What the page does there:

- **OPL's settings**: the file on a card or the stick, found by OPL's rule; a new file on the stick OPL starts from, else on a card with OPL's icon.
- **Start-up menu**: FreeMcBoot's or FunTuna's menu on a card, PS2BBL's buttons on a card or the stick, OSDMenu's menu, as found. Add item… offers the PS2's own menu, the disc and older items, but no hard-disk apps.
- Loadout Bay's own item isn't offered, as it starts only from the hard disk today. "Put Loadout Bay on the hard disk…" isn't offered either.
- The refuse rule counts an item another tool made that starts the stick's Loadout Bay (`BayPath`).
- The Apps page on such a PS2 must not fail. What it shows there is Left to the builder.

The check is part of this project's tests: PCSX2 with its hard disk off (below).

## Loadout Bay

No new commands, and the protocol stays 8. One guard rule changes. Today `is_opl_conf` in `ps2/src/guard.c` makes `conf_*.cfg` Confirm on the hard disk and on cards, but not on the USB stick, where OPL reads it at the root. That rule gets the stick's root too, so every OPL settings file Loadout writes is Confirm, as project 1's design lists them. It rides with Task 2c, the Loadout Bay step before this build: host C tests and a new dev version.

## Keyboard and look

- Ctrl+6 opens the page. Ctrl+Tab and Ctrl+Shift+Tab switch tabs; on the tab Segment, Left and Right do too.
- F5 is Connect again. **Ctrl+S** is Save… on the tab shown.
- OPL's settings: Tab moves through the controls in reading order, the arrows move within each Segment, and an address box moves on at "." or after three digits.
- Start-up menu: Up and Down select; **Alt+Up** and **Alt+Down** move the item; **F2** is Rename…; **Del** is Remove; **Insert** is Add item…. The access keys are in the labels. After Add, the new item is selected; after Remove, the next one; after a move, the moved one stays selected.
- Only the existing tokens and styles: AppText, AppMuted (notes), AppLabel (headings, summary), AppAccent (amber Save, the changed-row bar, the tab dot), AppWarn (refusal and safety lines), AppError via StatusPanel, AppSurface and AppBorder for the list. Type: Text.PageTitle, Text.Label (headings), Text.Body (labels, values), Text.Detail (notes), Text.Cell (the list).
- No chips on this page. Changed rows carry the amber bar; nothing else is decorated. The amber Save shows only while there is something it may save.
- Words: "memory card 1" and "memory card 2", as the PS2's slots are labelled, everywhere on the page, in `LauncherConfigs.Place` and so on the Apps page too. "Restore" is the one word for bringing back an older version (novice answer 9). "Undo changes" drops unsaved edits; Installed Games' "Re_vert" takes the same name.
- Never shown: `.bak`, ELF, Confirm/Never/Free, `name_OSDSYS_ITEM_n`, `LK_…`, keys like `hdd_mode`, but in the Start-up menu tab's **Show details**, for power users, which lists the selected item's or button's lines and the file's other settings as `key = value`, read-only. File names show only in the Settings file row, under a menu's heading, in the questions, the Restore dialog's list and the paths dialog's "In FREEHDB.CNF:" line. An item's paths show in its tooltip, in Show details and in the paths dialog. The SMB password shows only while the user holds it shown with the eye beside its box ("Show the password" / "Hide the password"); it never goes into the log, a question or a status, and the shown box keeps no undo.

## Testing

- **Host C** (`make -C ps2 test`), with Task 2c, for the one guard change: `mass0:/conf_opl.cfg` and `mass0:/conf_network.cfg` are Confirm, a `conf_*.cfg` in a folder of the stick stays Free, and the existing card and hard disk cases still pass.
- **.NET, against FakeLoadoutBay**, with real files as fixtures: `ps2/tests/fixtures` (FREEHDB-1966.CNF, FREEHDB-sample.CNF, FREEMCB-1966.CNF, PS2BBL.INI); Task 2c's real files (FunTuna's `FUNTUNA.CNF`, UMCS's `FREEMCB.CNF`, `PS2BBL.INI` and `OSDMENU.CNF`, PSBBN's generated `OSDMENU.CNF` and `OSDMBR.CNF`, Free HDBoot's and PS2BBL 1.2.0's default files); the owner's FREEHDB.CNF layout as Task 9c's tests use it; and `conf_opl.cfg`/`conf_network.cfg` as OPL 1.1 and OPL 1.2 write them (saved in PCSX2). Tests that fail first, for:
  - Which file OPL reads: the card rule (card 1's empty `OPL` folder hides card 2's file; card 1 missing), the start device, the stick before the hard disk, `__common`; the locks by place; the (i) tip's lines.
  - Reading and writing OPL's files: only changed lines, `key=value` with no spaces, the file's line ending kept, a missing key added at the end, unknown keys and comments byte for byte, a new file with CRLF, locked and hidden values never written, a network change written to the `conf_network.cfg` OPL reads now, on whichever device, and a new one beside `conf_opl.cfg`, with only the shown keys, only when none exists anywhere OPL looks.
  - Versions: HDD (GPT/MBR) hidden for 1.1, a 1.2 beta before Beta-2194, an unknown OPL and a followed fork; Default Menu's numbering on each side of Beta-2109 (or of 2024-08-15 for a beta known by its download's day, vetoed by its file's markers), Apps always 7, and the two choices when mixed or unknown.
  - The new-file rule: hard disk, the stick OPL starts from, the card OPL picks, the icon files written only with a new folder and never replaced, O3.
  - Menus: each launcher's strict parse (each fixture reads; a wrong key spelling, `_01`, `E4` or a bad line makes it read-only); the read order (number order, OSDMenu's line order); rename changes one line; remove takes every `path` and `arg_` line along; move renumbers 1 to N as one block; add takes the next number; 98 to 100 kept in order; OSDMenu's 200 items, repeated `arg_` lines and separators; no new `arg_` line ever written to a FreeMcBoot-family file; names fitted (é → e, 79 characters, `$` refused); PS2BBL add, change button, remove, No button refused unless replaced, Extended's `NAME_`/`ARG_` lines moving with their button; Add item…'s hard disk proof, FunTuna never offered hard-disk apps, Browser and the disc, older items from PC copies and never across Free HDBoot and FreeMcBoot; the effective files and their order (Free HDBoot's three places, PS2BBL 1.2.0's card file); "Save writes both" with the same items, and apart when they differ; the menu-off line; HOSDMenu on PSBBN read-only.
  - The refuse rule: each kind of way, now and after; no way yet; an unknown launcher; `ConfigUnparsed`; two candidate files; a menu switched off; a chained launcher; the PS2 as a whole; the controls disabled with their line; refused versions in the picker; the other tab's edits not counted; restore after a cut never refused.
  - Copies on this PC and Restore: a copy before every save and restore, its record, the picker's order and default, a version of one save restoring both OPL files.
  - A save cut short: a file missing, cut short or unreadable with its `.bak` or `.part` found at the next Connect on another page; the Restore it offers; a whole file, or one OPL rewrote, clearing the note.
  - The questions: Warn with Cancel first when HDD (APA), BDM or Applications goes Off, with the effect named; the menu's removal items; the leave-page question.
  - The page's states and texts (Appendix A), the re-read before Save (O14 merges, L12 doesn't), a card taken out (O13), a full card (O15), a lost connection (O17), guard refusals (O16), the password never in a log line or question.
  - The rail's new numbers, the tab dot, and ReadmeTests for the README's new labels.
- **PCSX2, the GUI**, with the hard disk as in dev.53's check (the owner's FREEHDB.CNF in `__sysconf/FMCB`, OPL 1.2 in `APPS/OPL`): change start modes and Default Menu on the hard disk file, then start OPL in PCSX2 and see them take; rename, move, add and remove menu items and read the file back (and see the menu in a launcher where PCSX2 can start one); see each refusal at its control; Restore from the `.bak` and from a copy on this PC; cut a card save by closing PCSX2 mid-write and see the next Connect offer Restore. Unique names (such as an item named "Loadout test 27") so one round settles each check. Screenshots go to an independent UX agent for review, as the owner's rule asks. No questions to the owner while the test windows are open.
- **PCSX2 with no hard disk**, the slim check: PCSX2's hard disk off, its network on, Loadout Bay started from the USB stick image. Connect, read the page, make the first settings file on card 1 (in PCSX2's card image), see the folder with OPL's icon in the PS2's browser, then start OPL from the stick and see the setting take. Then the same with an OPL a launcher starts from the stick, for the stick's file.
- **The owner's console only with the owner's OK** (answer 11: "Make sure the remote test doesn't break something. Just be careful.").
  - **OPL's settings tab is proven in PCSX2 first**, a card save on a copy card included, and the build reviewed, before anything is written on the owner's console.
  - **Then one careful remote save on the owner's real card 1** (`mc0:/OPL/conf_opl.cfg`): first copy every file in the card's `OPL` folder to the PC; save one harmless change (a value the owner already has, or BDM Start Mode Auto), with the old file kept as `.bak` on the card; read the file back and compare it byte for byte with what Loadout meant to write; then Restore previous settings…, and compare again with the PC copy. Anything unexpected: stop, and Restore.
  - **The start-up menu is checked remotely as before**: a read-only round first (Connect, and compare the page with what the TV shows), then a rename, seen on the TV after a restart, and restored.

## README and CHANGELOG

- **README**: a new paragraph, "Set up the PS2", after "Manage apps on the PS2": what PS2 Setup changes (OPL's start modes, Default Menu, Remember Last Played Game, BDM devices, the network and SMB share; the start-up menu's items, or PS2BBL's buttons, for FreeMcBoot, Free HDBoot, FunTuna, OSDMenu and PS2BBL); that it changes the file OPL reads and says which; that each save asks first and keeps the old file on the PS2 and a dated copy on this PC (in `Documents\PS2 Files\Settings`); Restore previous settings… and Restore previous menu…; that it keeps a way to start Loadout Bay; and that settings an OPL on the PS2 doesn't know stay as they are. The BDM Start Mode paragraph ("set it once and save OPL's settings") points to PS2 Setup as well. Texts that name "the memory card in slot 1" become "memory card 1".
- **THIRD-PARTY-NOTICES.txt** (shown on the About page): OPL's licence (AFL-3.0) for its two icon files, with where they come from.
- **CHANGELOG**: the 0.12.0 entry, and its earlier lines that name Ctrl+5 and Ctrl+6 put right with the shortcut move.
- ReadmeTests guard the new labels. Version `0.12.0-dev.N` per executable change, as always.

## Left to the builder

- Names and places in code: Core types for OPL's settings (find, read, plan, write), for the menus (parse, edit, write; one rule set per launcher), for the refuse rule, and for the copies on this PC; the App's page and tab view models. The page's state for each tab, and how one read feeds both.
- What "shown at start-up" means on a PS2 with several launchers (the hard disk boot flag, the markers), and when Loadout can't tell.
- Which item paths Loadout can check for " · missing" without slow reads (the hard disk's `APPS` is read anyway), and `B?DATA-SYSTEM`'s region letter.
- The value each launcher's own default file uses for the PS2's own menu and the disc.
- How a chained launcher is told (PS2BBL entries whose program is a FreeMcBoot or OSDMenu, by G5's folders and files).
- The strict parse rules per launcher, kept in step with Loadout Bay's `launchers.c` after Task 2c, with the exact key spellings from each launcher's source.
- The oldest Loadout Bay with path commands for cards and the stick, for P7.
- Settled: the PC reads each OPL ELF in `APPS` whole at each read (PsApps); an OPL a launcher starts outside `APPS` counts as unknown.
- Settled: by the version inside its ELF, else by the release its SHA-256 matches, the file's own feature strings vetoing a feature its day would give.
- The QuestionDialog extension for a Picker together with ChooseItem (PS2BBL's Add…), and the version picker with disabled entries and their reasons.
- Where OPL's icon files are kept (embedded, with their source commit) and the card room each case needs, for O15's number.
- Where another page's status links to PS2 Setup after a save cut short.
- Texts for cases the advice didn't word, in Loadout's tone, for the UX agent's review.
- Log lines for reads and saves (never the password).

## Calls I made

Each one line, for the owner to check. "(updated)" marks a call this round changed.

1. Answers vs UX advice: the refuse rule judges the PS2 as a whole ("the last way", answer 8), not each menu file as the advice's section 5 had it.
2. A launcher with two candidate files (Loadout can't tell which it reads) counts its Loadout Bay item only when every candidate file has it.
3. An OPL counts as a way only when an item or button starts it (the advice's definition); with no launcher Loadout knows, OPL's Apps tab counts whenever its modes are on.
4. FreeMcBoot's and Free HDBoot's own buttons (`LK_…`) that start Loadout Bay or OPL count as ways, though the page doesn't show or change them.
5. (updated) The refuse rule applies to Restore too: each version in the picker is judged, and a refused one is listed disabled with the reason.
6. (updated) Restore shows while a `.bak` or a copy on this PC is there, as a LinkButton at the save bar's left, disabled while the menu has unsaved changes; OPL's tab's says they are dropped.
7. A new card file goes in the `OPL` folder of the card OPL picks (card 2 when only card 2 has one, or when card 1 is missing), else card 1 (answer 7 says card 1).
8. A hard disk without OPL's partition counts as no hard disk for the new-file rule.
9. "The stick OPL starts from" means a launcher starts an OPL from `mass0`; the file goes at the stick's root.
10. Loadout carries OPL's own `icon.sys` and `opl.icn` (AFL-3.0, noted in THIRD-PARTY-NOTICES.txt) and never replaces ones already there.
11. OPL's network defaults come from opl.c (NetBIOS, empty Share and User), not "PS2SMB"/"GUEST" as the advice said.
12. OPL's lines are written as `key=value` with no spaces (OPL doesn't trim keys), new files in CRLF.
13. (updated) A save keeps item numbers unless the order changed; then 1 to N as one block, which suits FreeMcBoot's number order and OSDMenu's line order.
14. (updated) Every `_OSDSYS_ITEM_<n>` key goes with its item, all `path` lines and repeated `arg_` lines in order; no new `arg_` line is ever written to a FreeMcBoot-family file.
15. Each of `conf_opl.cfg` and `conf_network.cfg` is written only when one of its values changes; Restore puts back each file of the chosen save (replaces an earlier "write both on every save", after answer 12).
16. Network values shown are the ones OPL would read, also when it takes them from another device; a `conf_network.cfg` OPL doesn't read (one on the stick with no `conf_opl.cfg` there) is left alone, and with no other, the new one goes beside `conf_opl.cfg`.
17. With `ConfigUnparsed`, every menu is read-only with `PlanAsync`'s words; OPL's tab still works.
18. (updated) Add item… offers the hard disk's apps (with `AddBayEntry`'s hard disk proof), the PS2's own menu, the disc and older items (novice answer 3); the stick's Loadout Bay isn't offered.
19. An OPL known only by name counts as unknown, and "every OPL" means 1.1.0 and later.
20. With two OPLs reading different files, the tab edits the hard disk OPL's file.
21. One guard rule changes in Loadout Bay: the stick's root `conf_*.cfg` becomes Confirm.
22. The SMB password never goes into the log, a question or a status.
23. (updated) Closing Loadout with unsaved PS2 Setup changes asks first and drops them; leaving the page asks too and keeps them.
24. (updated) A `.bak` or a PC copy Loadout can't read safely is never restored (listed disabled).
25. "Put Loadout Bay on the hard disk…" shows only while the PS2 has no way to start Loadout Bay, under the page's status.
26. New muted lines on OPL's tab for no way yet: "OPL's Apps tab lists Loadout Bay once Applications Start Mode is on."
27. After every save, the page reads again on a new connection, so Loadout Bay's guard sees the new menu.
28. No new SpeedTest commands: console tests use `path get|put --confirmed`.
29. No new README picture unless the owner wants one at the release.

Builder's calls from the first builder check, accepted:

30. The other tab's unsaved edits are kept through the automatic read that follows a save.
31. OPL's own card rule decides when card 1 is missing (card 2 if it is a PS2 card).
32. Default Menu's Apps is written as 7, whatever OPL's version.
33. A followed OPL fork (a GitHub project Loadout follows) is treated as an OPL Loadout doesn't know.
34. The existing card and stick path commands are enough: every overwrite keeps a `.bak`.
35. The CHANGELOG's Ctrl+5 and Ctrl+6 lines are put right with the shortcut move.

New in this round:

36. Copies on this PC go in `Documents\PS2 Files\Settings\<date time>\<place>\<path>`, beside project 4's `Deleted`, with a record in `data\loadout.sqlite`; no Settings row of their own until project 4's "Files backups" row covers the folder.
37. Restore's picker: "Before your last save · on the PS2" first and default, then the PC copies newest first; OPL's two files go back together as one save.
38. A save cut short is found at the next Connect on any page (missing, a prefix of what was sent, or unreadable, with its `.bak` or `.part` there); its Warn and Restore button live on PS2 Setup, and the Restore isn't judged by the refuse rule.
39. The OPL save question is a Warn with Cancel first only when HDD (APA), BDM or Applications Start Mode goes Off; ETH going Off stays a plain question.
40. Refusals at the control: the Off segments and Remove are disabled with the line in a tooltip and beside them; PS2BBL's No button rule stays in the save bar, as it is about two edits together.
41. Every OPL setting gets a plain line, network fields included, in words proposed here for the UX review; the start modes' group note becomes Segment tooltips; the Settings file row is one line with an (i) tip.
42. "Memory card 1" everywhere, in `LauncherConfigs.Place` too, so the Apps page's texts change with it.
43. "HOSDMenu's menu" for OSDMenu on the hard disk, "OSDMenu's menu" on a card; the Apps page's chips follow.
44. Novice answer 11 applies to every launcher whose read file Loadout can't tell (FreeMcBoot, FunTuna, OSDMenu, PS2BBL); when the files' items differ, they show apart and save one at a time.
45. Free HDBoot's files are ranked stick, hard disk, card 1, card 2 (R3CONFIGURATOR's order, unverified); a file below the one read, and the stick's next, isn't shown.
46. Menu names are fitted (é → e, cut to 79) with a muted note, as project 4 fits names; only a leading "$" is refused; 79 characters for every launcher.
47. A PS2BBL key that looks like a button key in another spelling, or `E4` and up in upstream PS2BBL, makes the file "can't read every line".
48. A chained launcher's items count as ways only while a PS2BBL button starts it; changing a No button entry that starts a launcher asks first.
49. A menu switched off in its launcher's settings is shown with a line, stays editable, and its items aren't ways.
50. HOSDMenu on a PSBBN disk is read-only, and its items count as ways as they are; the Apps page's "add Loadout Bay" leaves it out too.
51. An older item comes back with its name and paths; its `arg_` lines only into an OSDMenu file; never across Free HDBoot and FreeMcBoot files.
52. PS2BBL's Add… offers the same choices as Add item….
53. An item's tooltip shows its paths, read-only, for power users.
54. The leave-page question's default is Stay; leaving keeps the edits.
55. A dot on a tab with unsaved edits, and no dot on the rail (the leave question covers it).
56. Installed Games' "Re_vert" becomes "Undo changes" in this build, so dropping unsaved edits has one name.
57. The stick's conf guard rule (call 21) rides with Task 2c.
58. The STARTS words for the new places and values are proposals; the builder checks each value's meaning.
59. The memory card emulator note lives in a card menu's (i) tip, not as a visible line.
60. " · missing" replaces " · not there"; the FreeMcBoot family adds "FreeMcBoot doesn't show it".
61. The harmful-change item names the hard disk's game count only when Installed Games counted it this session.

New in project 2:

62. Restore of OPL's settings stays offered with unsaved changes and says they are dropped (U4).
63. Power users get Show details, the eye, the restore preview, "Another program on the PS2…" and "Choose another place…" (owner, 2026-11-28); "change paths of an existing item" and "restore one file of a pair" were dropped.
64. An OPL's version is read from inside its ELF (owner's F4 answer).

## Open for the owner

**Settled at the owner's approval (2026-11-27):** all five as recommended: (1) the power-user ways in come with project 4; (2) the Apps page's launcher-file writes (Loadout Bay's menu item) keep PC copies, app files don't; (3) two PS2s share the copy list until project 3's console ID, then it is filtered by console; (4) the Save question adds one line suggesting Loadout Bay's own menu item first, with no refusal; (5) a switched-off menu is named and left as it is.

Each with a recommendation; nothing here is built until the owner says so.

1. **Power-user ways in, one step away** (novice review): "Another file on the PS2…" at the end of Add item…'s picker, and "Add to the start-up menu…" on an ELF in Files; "Show in Files" on the Settings file row and a menu's heading; "Edit another copy…" in the Settings file tip. They need project 4's browser. Recommended: add them with project 4. Partly settled in 0.12: "Another program on the PS2…" is Add item…'s and PS2BBL Add…'s last choice, with typed paths checked on the PS2 and no browser. "Add to the start-up menu…" on an ELF in Files, "Show in Files" and "Edit another copy…" stay with project 4.
2. **Copies on this PC for the Apps page's writes.** The cross-doc rule keeps a PC copy for every write that keeps a `.bak`; novice answer 2 was about menus and settings. Recommended: the Apps page's launcher-file writes (adding Loadout Bay's item) use this page's copies; app files (ELF, `title.cfg`, `loadout.cfg`) don't, as they can be downloaded again and Restore previous version… exists.
3. **Two PS2s on one PC.** Until project 3's console ID is in Loadout Bay, the Restore picker may list another PS2's copy of the same file (dated, same place). Recommended: accept for now; filter by console once the ID comes.
4. **A card save when OPL's settings on that card are the only way to start Loadout Bay.** A save cut short there can leave OPL with its defaults (Apps tab off) and no way in until the card is fixed from elsewhere. Recommended: the Save question then adds one line suggesting Loadout Bay's own menu item first, with no refusal.
5. **A menu switched off in its launcher's settings** (`hacked_OSDSYS`, `OSDSYS_custom_menu`). Recommended: say so and leave it, as other launcher options stay out.

## Appendix A: page and tab states

Each status is a headline / detail pair. Empty states are an EmptyState card with a headline, a detail and buttons.

**Page**

- P1 Not connected, no address: card "Connect to see the PS2's setup" / "PS2 Setup changes OPL's settings and the PS2's start-up menu from this PC." [Connect] [Find Bay]. Status Idle "Not connected" / "Set the PS2's address in Settings, or Find Bay."
- P2 Not connected, address set: detail "Start Loadout Bay on the PS2, then Connect."
- P3 Reading: Busy "Reading the PS2's setup" / "Loadout Bay at 192.168.77.2." [Cancel]
- P4 Can't reach: Error "Couldn't reach Loadout Bay" / the message (it names the address, else "Loadout Bay at 192.168.77.2. " before it), with the link "Open Settings", plus "The page shows what Loadout read at 10:12; Connect again reads it fresh." while an earlier read is shown
- P5 Read failed: Error "Couldn't read the PS2's setup" / <message>, plus "The page shows what Loadout read at 10:12; Connect again reads it fresh." while an earlier read is shown
- P6 Cancelled: Warn "Reading cancelled" / "Connect again reads the PS2's setup.", or "The page shows what Loadout read at 10:12; Connect again reads it fresh." while an earlier read is shown
- P7 Loadout Bay too old (no path commands for cards and the stick): card "Update Loadout Bay to change the PS2's setup" / "Loadout sends Loadout Bay 0.12.0 to the PS2 in place of 0.11.2, where it was started from, and keeps the old file. Then it reads the PS2's setup." [Update Loadout Bay]. A failed update: Error "Loadout couldn't update Loadout Bay" / the message, and the Logs line "PS2 Setup couldn't update Loadout Bay: <message>" (SetupTexts.UpdateFailed, UpdateFailedLog). Status Warn "Loadout Bay 0.11.2 can't read the PS2's setup" / "This Loadout changes it with Loadout Bay 0.12.0."
- P8 Loadout Bay installs a game: Warn "Loadout Bay is installing a game" / "The PS2's setup can change when it's done."
- P9 Installed Games reads: Warn "Loadout Bay is busy" / "Installed Games is reading from it. Try again when it's done."
- P10 Read: Ok "The PS2 starts with Free HDBoot" (or "…with Free HDBoot or FreeMcBoot", "…with PS2BBL", "Loadout doesn't know how this PS2 starts") / "Loadout Bay 0.12.0 at 192.168.77.2 · OPL 1.2 beta 2271 reads its settings from the hard disk". Ok only while Loadout knows how the PS2 starts and an OPL reads a settings file; else the same words as Idle.
- P11 Connect again with unsaved changes: Question "Read the PS2's setup again?" / "Changes you haven't saved are dropped: 3 in OPL's settings, 1 in Free HDBoot's menu." [_Read again] [Cancel]
- P12 A save cut short, found at Connect: Warn "OPL's settings on memory card 1 weren't saved whole" / "The PS2 went off or the card came out while they were saved." [Restore memory card 1's settings…] ("Restore memory card 2's settings…", "Restore the USB stick's settings…", "Restore the hard disk's settings…"); for a menu, "Free HDBoot's menu on the hard disk wasn't saved whole" / the same detail, [Restore Free HDBoot's menu…]. On another page: Warn with the same headline and the link "Open PS2 Setup".

**OPL's settings**

- O1 File read: "Which file, and why that one".
- O2 No settings file: Settings file "None yet", with a note by place:
  - Hard disk: "OPL uses its own defaults, shown here. Save makes conf_opl.cfg on the hard disk, in OPL's partition, which OPL reads when no memory card holds its settings."
  - Stick: "OPL uses its own defaults, shown here. Save makes conf_opl.cfg on the USB stick, which OPL reads when no memory card holds its settings."
  - Card: "OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 1, where OPL looks first."
  - Memory card 2, chosen (Choose another place…): "OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 2, which OPL reads first while memory card 1 has no OPL folder."
  - After the note, the link "Choose another place…" whenever two places or more can take the file (No settings file yet, "Choose another place…").
- O3 No settings file, and no hard disk, no stick OPL starts from, no card: Save off, with the bar line "Put a memory card in slot 1 and Connect again: OPL's settings go there."
- O4 No conf_network.cfg that OPL reads, and none anywhere OPL looks (NETWORK SETTINGS shown): note under the heading "OPL uses its own network defaults, shown here. Save adds conf_network.cfg beside conf_opl.cfg."
- O5 No OPL on the PS2 and no settings file: tab card "No OPL on the PS2" / "Install OPL on the Apps page, then set it up here." [Go to Apps]. Without OPL's partition: no button, "Loadout installs OPL only into OPL's partition on a hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition. If you start OPL from a memory card or a USB stick, put it in the PS2 and choose Connect again." (OplTexts.NoOpl)
- O6–O8 Hidden settings: "Settings an OPL on the PS2 doesn't know".
- O9 A file Loadout can't read safely (not `key=value` text, or too big): all controls disabled, and under the Settings file row in AppWarn: "Loadout can't read conf_opl.cfg safely, so it changes nothing in it."
- O10 A multi-install card, or a place the guard never changes: controls disabled, with "FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves can be changed on the Memory cards tab." or the guard's reason. (As built, project 3's Task 19d; the memory cards design's "Multi-install cards".)
- O11 Saving: Busy "Saving OPL's settings" / "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done." (on the hard disk: "To conf_opl.cfg on the hard disk, in OPL's partition."). No Cancel.
- O12 Saved: Ok "OPL's settings are saved" / "OPL uses them the next time it starts.", then what the save made first ("A new OPL folder with OPL's icon is on memory card 1." / "OPL's icon was added to memory card 1's OPL folder."), then "The old file is kept on the PS2 and on this PC." ("The old files are kept…" for two) only when it replaced a file. (OplTexts.Saved)
- O13 Card taken out since the read: Warn "Memory card 1 isn't in the PS2" / "Nothing changed. Put it back and choose Save again." (the stick: "The USB stick isn't in the PS2"; the hard disk: "Loadout Bay can't reach the PS2's hard disk" / "Nothing changed. Connect again, then choose Save again."). The changes stay for that file until it is back (OplForm.Away); Save's read says O13 meanwhile.
- O14 File changed on the PS2 since the read: Loadout reads it again, applies your changed keys over it, and shows Warn "OPL's settings changed on the PS2" / "Loadout read them again and kept your changes. Check them and choose Save again.", the detail preceded by what changed there: "Changed there: Network games (ETH Start Mode): Auto → Manual." (OplTexts.NotSaved)
- O15 Card full: Error "There isn't room on memory card 1" / "OPL's settings need 23 KB more on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Save again. Nothing changed." (stick/hard disk: "Free some room there, then choose Save again."). The number is the real need: more with a new OPL folder and its icon. A stop after the icons in an OPL folder the save made takes that folder away again; one that kept icons says so ("Only OPL's icon is added on memory card 1." and the two siblings) (OplTexts.NoRoom).
- O16 Guard refused: Error "Loadout Bay keeps this file as it is" / "<reason>. Nothing changed."
- O17 Connection lost while saving: Error "OPL's settings may not be saved whole" / "The connection was lost while Loadout Bay was saving them. Connect again checks them and offers to restore the previous ones if needed."
- O18 Restored: Ok "OPL's previous settings are restored" / "conf_opl.cfg on memory card 1 is back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC)." ("…before the change of 28 Nov 2026 at 10:12 (the copy on the PS2).", "Just before/after…" per the label's side), "OPL uses them the next time it starts." ("it" for one file), what it made first, and "The ones they replaced are kept, on the PS2 and on this PC." ("The one it replaced is kept, …") only when it replaced a file. (OplTexts.Restored/Back)
- **F21** A read that finds OPL reading another settings file than the one the changes were made for drops them, once, with Warn "Your changes to OPL's settings were dropped" / "Your changes were for conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped: Network games (ETH Start Mode): Off → Auto." ("OPL now has no settings file"; for a place chosen for a new file that is no longer offered: "Your changes were for a new conf_opl.cfg on memory card 2, so they were dropped: Settings file on memory card 2; … Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL folder."). A file whose card or stick is out keeps them (O13). (OplTexts.Dropped, DroppedHeadline)

**Start-up menu**

- L1 Read: "The list" and "PS2BBL's buttons".
- L2 No launcher Loadout knows: tab card "Loadout doesn't know how this PS2 starts its programs" / "So it leaves its start-up as it is. If your PS2 starts from a memory card or a USB stick, put it in and Connect again."
- L3 PSBBN's start-up (osdmbr): card "OSDMenu's start-up, as PSBBN sets it up, has no menu Loadout can change" / "Loadout leaves it as it is."
- L4 HOSDMenu on a PSBBN disk: the menu shown read-only, with the line under the heading "PSBBN's installer rebuilds this menu each time you sync from the PC, so Loadout leaves it as it is."
- L5 A file Loadout can't read every line of: the items it could read are shown, the toolbar and Save are disabled, and the line under the heading is in AppWarn: "Loadout can't read every line of FREEHDB.CNF, so it changes nothing in Free HDBoot's menu."
- L6 Multi-install card: the same, with "FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or the start-up menu there. The card's saves can be changed on the Memory cards tab." (The Apps page says the same of the card its launcher's menu is on.)
- L7 A place the guard never changes: the same, with the guard's reason, or "Loadout Bay never changes FreeMcBoot's settings on memory card 1."
- L8 An empty menu: the list's empty text "Free HDBoot's menu has no items. Add one."
- L9 Full: the Add item… and Add… tooltips.
- L10 Saving: Busy "Saving Free HDBoot's menu" / "To FREEHDB.CNF on the hard disk." (on a card: "To FREEMCB.CNF on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."; with "Save writes both": "To FREEMCB.CNF on the USB stick and on memory card 1. …")
- L11 Saved: Ok "Free HDBoot's menu is saved" / "You'll see it the next time the PS2 starts. The old file is kept on the PS2 and on this PC."
- L12 File changed on the PS2 since the read: Warn "Free HDBoot's menu changed on the PS2" / "Loadout read it again. Nothing was saved; make your changes again."
- L13 The card cases as O13, O15 and O17, with "Free HDBoot's menu" in place of "OPL's settings".
- L14 Restored: Ok "Free HDBoot's previous menu is restored" / "FREEHDB.CNF on the hard disk is back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC). You'll see it the next time the PS2 starts." (MenuTexts.Restored)
- L15 A menu switched off: the muted line under the heading, "Free HDBoot's menu is switched off in its settings, so the PS2 doesn't show it. Loadout leaves that setting as it is."
- L16 PS2BBL's No button left empty: Save off, with "Something must start when no button is held: give No button another app first."
- L17 Two candidate files with different items: the muted note "These two files have different items, so Loadout changes them one at a time." ("These files have different items, so Loadout changes them one at a time." for three)
- L18 A change that would leave a file with nothing in it (an OSDMenu file or PS2BBL's file that holds only items or buttons, all removed): Save off, with the warning "Loadout can't save a menu file with nothing in it: keep at least one item." (PS2BBL: "Loadout can't save PS2BBL's file with nothing in it: keep at least one button's program.")

**The paths dialog** (MenuPaths.cs, MenuTexts.cs)

- PA1 a row's state beside its path: "Found", "Not found", "Can't check", "Found as myapp.elf" with the link "Use myapp.elf" (puts that name in the box and checks again). Either memory card with one card out is Can't check unless the other card has the file.
- PA2 a row not found says what the check saw at the deepest folder there: "Memory card 1 has no folder APPS.", "APPS on memory card 1 has no folder WLE, only wle.", "APPS on memory card 1 holds WLE.ELF and OPNPS2LD.ELF." (programs first, three at most, "and 3 more"), "APPS on memory card 1 holds no files, only the folders WLE and OPL." (a folder of folders, three at most, "and 2 more"), "The hard disk has no partition __foo."; can't check: "Loadout couldn't check MYAPP.ELF: the USB stick isn't in the PS2." (… memory card 1 / no memory card is in the PS2 / the hard disk isn't in the PS2 / Loadout Bay couldn't read its folder); capitals: "A memory card tells capitals apart, so Free HDBoot wouldn't find MYAPP.ELF."
- PA3 every row checked and none found (AppWarn): each row's sentence, then "Loadout doesn't find any of these files on the PS2, and Free HDBoot hides an item none of whose files is there. Check the paths and choose Add again." (one row: "this file", "the path"; OSDMenu "…and OSDMenu can't start an item none of whose files is there."; PS2BBL "…and PS2BBL can't start R1's program while none of its files is there."); with a row found in other capitals: "Choose Use myapp.elf, or check the path." Button stays "_Add" (a new check).
- PA4 the check: "Checking on the PS2…" (rows off, Cancel on); "Couldn't reach Loadout Bay, so Loadout couldn't check the files."; "Loadout Bay is installing a game. Try again when it's done."; "Loadout Bay is busy. Installed Games is reading from it. Try again when it's done."; "Loadout Bay is busy. The Apps page is using it. Try again when it's done."
- PA5 problems, button off: "Path 1: a name goes between each two /.", "Path 1: a name can't end in . or a space.", "Path 1: a name holds 64 characters at most.", "Path 1 is too long: a launcher reads 255 characters at most.", "Path 1: a partition whose name starts with PP. holds a game, not a program.", "Path 1: a partition's name holds 32 characters at most.", "Path 2 is the same as path 1.", "Path 2: type a path or choose None."
- PA6 one row found: "_Add" adds as checked; the others' sentences and "Free HDBoot skips a path it doesn't find and tries the next." as a plain note. None found, one couldn't be checked: "_Add anyway" with "Free HDBoot shows the item only when it finds one of its files." (OSDMenu "…starts the item only when…"; PS2BBL "PS2BBL starts R1's program only when it finds one of its files.").
- PA7 the 512 files: "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you don't use first." (MenuTexts.GuardFull); PS2BBL's Add… status headline "Loadout didn't add it". PA7 at Save, the save bar's warning and the detail of a Save refused on the PS2 as it is then (with " Nothing changed."): "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you added, or save without it first." (MenuTexts.GuardFullAtSave). PA7 at a restore, the detail of Restore previous menu… or of the restore after a save cut short refused so: "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you don't use from another start-up menu and save it, then choose Restore previous menu… again. Nothing changed." (the restore's own button; MenuTexts.GuardFullAtRestore).
- PA8 no hard disk: "FreeMcBoot on memory card 1 starts nothing from the hard disk, so the hard disk isn't offered." / "FunTuna has no hard disk support, so the hard disk isn't offered."
- PA9 a paste the dialog doesn't take, as a plain note until the next edit: a hard disk's value whose partition the list lacks, "Loadout didn't paste it: the partition __foo isn't in the list. Choose a partition from the list, then type the path."; a path pasted into a row on None, "Choose a device first, or paste a whole path such as mc0:/APPS/WLE.ELF.", which is also that path box's tooltip and help text (MenuPaths.PasteRefusal, NoDeviceHelp).

## Appendix B: questions and dialogs

All are QuestionDialog. The card sentence, wherever a write goes to a card: "Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."

**Save OPL's settings?**

- Kind Question, Save the default; **Kind Warn, Cancel the default** when HDD (APA), BDM or Applications Start Mode goes Off. A Warn adds "A start mode turned off hides its games or apps in OPL until you turn it on again." (OffRisk); a card save while OPL's Apps tab there is the only way adds Open item 4's line "OPL's Apps tab is the only way to start Loadout Bay on this PS2, and it depends on this file: add Loadout Bay to a start-up menu first, and it starts whatever happens to this card." (OplTexts.OnlyWay)
- Body, file on the hard disk or the stick: "OPL reads them from conf_opl.cfg on the hard disk, in OPL's partition. Only the settings below change; the rest stay as they are. The old file is kept on the PS2 and on this PC. OPL uses the new settings the next time it starts."
- On a card, the body ends with the card sentence.
- With conf_network.cfg to be made: "conf_network.cfg is made beside it for the network settings."
- With the network settings on another device: "The network settings change in conf_network.cfg on the hard disk, where OPL reads them."
- With no settings file yet, the body is by place:
  - Hard disk: "OPL has no settings file yet. Loadout makes conf_opl.cfg on the hard disk, in OPL's partition, which OPL reads when no memory card holds its settings. Every setting not shown here keeps OPL's own default. OPL uses the new settings the next time it starts."
  - Stick: "OPL has no settings file yet. Loadout makes conf_opl.cfg on the USB stick, which OPL reads when no memory card holds its settings. Every setting not shown here keeps OPL's own default. The settings are there while this USB stick is in the PS2."
  - Card: "OPL has no settings file yet. Loadout makes conf_opl.cfg in an OPL folder on memory card 1, with OPL's icon, where OPL looks first. Every setting not shown here keeps OPL's own default." and the card sentence.
  - Memory card 2, chosen: "OPL has no settings file yet. Loadout makes conf_opl.cfg in an OPL folder on memory card 2, with OPL's icon, which OPL reads first while memory card 1 has no OPL folder. Every setting not shown here keeps OPL's own default." and the card sentence. A stick chosen while OPL starts from the hard disk with OPL's partition: "…, which OPL reads when neither a memory card nor the hard disk holds its settings." (OplTexts.cs, the no-file body)
- Items, one per change: "Apps (Applications Start Mode): Manual → Auto", "Default Menu: HDD Games → Apps", "IP Address: 192.168.0.10 → 192.168.0.20". A password change reads "Password: changed". A change to Off that hides something names it: "Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the games and apps on the hard disk" (", Loadout Bay's among them" after it only while Loadout Bay is in OPL's Apps). A chosen place is the first item: "Settings file: on memory card 2". Items are headed "In conf_opl.cfg:" and "In conf_network.cfg:" when both change; a start mode by its plain name: "USB games (BDM Start Mode): Off → Auto".
- Buttons "_Save" / "Cancel".

**Restore previous settings** (Restore previous settings…; Kind Question; Warn with Cancel the default when a version turns a start mode Off)

- Body: "conf_opl.cfg on memory card 1 goes back to the version you choose. Settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way." It names the files by name and place ("conf_opl.cfg and conf_network.cfg on memory card 1 go back…"); adds "Your unsaved changes on this page are dropped too." with unsaved changes, the left-out count ("1 copy on this PC was changed, deleted or can't be opened since, so it isn't listed."), and the card sentence; a version that turns a start mode Off adds "A start mode turned off hides its games or apps in OPL until you turn it on again." Onto no file: "Loadout makes conf_opl.cfg from the version you choose, in an OPL folder on memory card 1 with OPL's icon." (SetupRestore.Question)
- Picker "Version": as "Copies on this PC, and Restore" says, with "Restoring this version changes:" under it. Disabled ones end with " · Loadout Bay could no longer be started", " · can't be read safely" or " · the same as the file now".
- Buttons "_Restore" / "Cancel".

**Where should OPL's settings go?** (Choose another place…; OplTexts.Place*, OplFiles.Places/Line/Label)

- Kind Question. Body: "OPL has no settings file yet. Choose where Save makes it."
- Picker "Place", plain lines of one fixed height, Loadout's own place first with " · recommended", then OPL's order for the OPL a launcher starts (memory card 1, memory card 2, then the device it starts from, the stick and the hard disk): "Memory card 1 (mc0:/OPL)", "Memory card 2 (mc1:/OPL)", "USB stick (mass0:/conf_opl.cfg)", "Hard disk, in OPL's partition (hdd0:+OPL)" ("…OPL's folder (hdd0:__common/OPL)").
- Each place's line: card 1 "OPL looks here first. Loadout makes an OPL folder here, with OPL's icon." ("OPL's folder is here already."; + " OPL then looks at memory card 1 instead of memory card 2's OPL folder." while only card 2 has one); card 2 "OPL reads it only while memory card 1 has no OPL folder."; stick "OPL reads it only while this USB stick is in the PS2 and no memory card holds OPL's settings. BDM Start Mode is then always Auto." ("neither a memory card nor the hard disk holds" when OPL starts from the hard disk); hard disk "OPL reads it only while no memory card holds OPL's settings. HDD (APA) Start Mode is then always Auto." (1.1s: "HDD Device Start Mode"). Loadout's own place's line starts "Loadout keeps OPL's settings here. " and reads "OPL reads them while …; … is then always Auto."
- Muted note, the places not offered, one form: "Memory card 1 isn't offered: it isn't in the PS2.", "Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL folder.", "The USB stick isn't offered: it isn't in the PS2.", "The hard disk isn't offered: Loadout Bay doesn't see a hard disk with OPL's partition.", "Memory card 1 isn't offered: FreeMcBoot is set up on it for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves can be changed on the Memory cards tab.", or the guard's reason after the colon.
- Buttons "_Choose" / "Cancel".

**Add an item to Free HDBoot's menu** (Add item…)

- Picker "Starts": the apps on the hard disk, Loadout Bay first when this menu doesn't start it, each " (already in the menu)" when it is there already; "The PS2's own menu"; "The disc in the drive"; older items, as "Browser · in the menu until 26 Nov 2026"; "Another program on the PS2…" last.
- Text "Name in the menu", starting with the app's title or the older item's name; fitted as typed, with its muted note.
- Note: "It goes above Free HDBoot Configurator, Restart System and Shutdown System, which stay at the bottom; Move up and Move down change its place." (one: "…, which stays at the bottom; …"; a menu with none kept at the bottom: "It goes at the end; Move up and Move down change its place."); with "Another program on the PS2…" chosen the button reads "_Next…" and the note under Starts is "Then type where it is on the PS2. A program on this PC goes onto the PS2 from Apps first." ("Apps" a link). (MenuTexts.AddNoteFor, AnotherProgramNote)
- Buttons "_Add" / "Cancel".

**Rename "Loadout Bay"** (Rename…), with the muted line "Starts: Loadout Bay, on the hard disk" (MenuTexts.RenameTitle and line)

- Text "Name in the menu", starting with the current name; fitted as typed, with its muted note.
- Buttons "_Rename" / "Cancel".

**Let PS2BBL start an app** (PS2BBL's Add…)

- Picker "Hold": the free buttons, L2 first, as Loadout Bay's entry picks (No button first when it is empty); what it starts as ChooseItem items, the same choices as Add item…, and the last item "Another program on the PS2…", whose button then reads "_Next…", its note under the list.
- Buttons "_Add" / "Cancel".

**Add "My app" to Free HDBoot's menu** / **Let PS2BBL start another program on R1** (the paths dialog, after "Another program on the PS2…"; MenuPaths.cs)

- Body: "Free HDBoot tries these in order and starts the first one it finds. Type each file's folders and name as they are on the PS2." (PS2BBL: "PS2BBL …").
- Rows "Path 1" to "Path 3": a device ("Memory card 1", "Memory card 2", "Either memory card", "USB stick", "Hard disk", "None"; the hard disk only where the launcher starts programs from it, PA8), the hard disk's "Partition on the hard disk" (a list of OPL's partition, those the launchers' files name, `__common`, `__sysconf`, `__system` where the read saw the hard disk; typed only where it saw none), "/" and the path. A whole value pasted into a path (`mc0:/APPS/WLE.ELF`) sets the device; a row set to None loses its path, and its path box, which takes no typing, says in its tooltip and help text "Choose a device first, or paste a whole path such as mc0:/APPS/WLE.ELF."; a paste it doesn't take says why (PA9). Screen readers name a row "Path 1: mc0:/APPS/WLE.ELF".
- Hint: "For example APPS/WLE/WLE.ELF. Names hold letters, digits, spaces and _ . - + ( ); / goes between folders; the file's name ends in .elf." (MenuPaths.Hint). Values line: "In FREEHDB.CNF: mc0:/APPS/MYAPP.ELF, mass:/MYAPP.ELF".
- Buttons "_Add" ("_Add anyway", PA6) / "Cancel"; X and Esc are Cancel, and a check still running then adds nothing. States and notes: Appendix A's PA.
- Save's question items: "Added: My app · starts MYAPP.ELF on memory card 1, or MYAPP.ELF on the USB stick"; PS2BBL "Added: MYAPP.ELF on memory card 1 on R1".

**Change the button for wLaunchELF** (Change button…)

- Picker "Hold": the free buttons.
- Buttons "_Change" / "Cancel".

**Stop PS2BBL starting FreeMcBoot by itself?** (Remove or Change button… on a No button entry that starts a launcher; Kind Warn, Cancel the default)

- Body: "When no button is held, PS2BBL starts FreeMcBoot, which shows the menu you see when the PS2 starts. After this, the PS2 shows that menu only from a button that starts FreeMcBoot."
- Buttons "_Go on" / "Cancel".

**Save Free HDBoot's menu?** (Kind Warn, Cancel the default)

- Body: "Free HDBoot reads its menu from FREEHDB.CNF on the hard disk. Only its menu items change; its other settings stay as they are. The old file is kept on the PS2 and on this PC, so the previous menu can be restored." With "Save writes both": "FreeMcBoot may read its menu from FREEMCB.CNF on the USB stick or on memory card 1, so Loadout changes both alike. …"
- The card sentence when a file is on a card.
- Items: "Renamed: wLaunchELF → wLE 2026", "Moved: Loadout Bay, now 1st", "Removed: Browser", "Added: NHDDL", "Removed: Open PS2 Loader · no menu item starts OPL after this". PS2BBL: "Added: wLaunchELF on R1", "Moved: wLaunchELF from R1 to L1", "Removed: wLaunchELF on R1", "No button: Open PS2 Loader → NHDDL".
- Buttons "_Save menu" / "Cancel".

**Restore previous menu** (Restore previous menu…; Kind Warn)

- Body: "FREEHDB.CNF on the hard disk goes back to the version you choose. The PS2 reads it when it starts, so choose a version you know works. Items and settings changed since then, here or on the TV, go back too. The current file is kept on the PS2 and on this PC, so you can switch back the same way." with the left-out count and the card sentence. (SetupRestore.Question)
- Picker "Version", as for OPL's settings.
- Buttons "_Restore" / "Cancel".

**Leave PS2 Setup?** (leaving the page with unsaved edits; Kind Question, Stay the default)

- Body: "2 changes in OPL's settings and 1 in Free HDBoot's menu aren't on the PS2 yet. They wait here until you save them."
- Buttons "_Stay" / "Leave".

**Close Loadout?** (closing with unsaved PS2 Setup changes; Kind Question)

- Body: "Changes you haven't saved on PS2 Setup are dropped: 3 in OPL's settings, 1 in Free HDBoot's menu."
- Buttons "_Close" / "Cancel".
