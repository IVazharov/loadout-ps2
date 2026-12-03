# Console control, part 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Loadout Bay gets guarded file commands on device paths, a launcher-menu entry of its own and a fence for game installs on APA-Jail disks; Loadout gets an Apps page that installs, updates, restores and removes PS2 apps; the owner's console ends with wLaunchELF and Loadout Bay reachable for good.

**Architecture:** Pure C units on the Bay side (path parsing, the guard's classes, launcher-config parsing, APA-Jail parsing) are host-tested; thin console-side units (setup detection, path operations, command handlers) use them. The PC side adds wire records and client methods, a Core `Apps` namespace (known-app releases, apps on the PS2, install plans, launcher entries) and an `AppsViewModel` page. The protocol version stays 8; new commands take numbers 27 to 35.

**Tech Stack:** C with ps2sdk (fileXio, our `loadout-hdd.irx` APA driver), host `cc` tests via `make -C ps2 test`; C# .NET 10, WPF, xUnit; SpeedTest (developer CLI).

**Spec:** `docs/superpowers/specs/2026-11-26-console-control-design.md` (approved 2026-11-26). Research behind the guard: `%USERPROFILE%\Documents\Loadout-Research\console-hacks\report.md`.

## Global Constraints

- Branch `next`, main checkout. Every commit that changes an executable raises `VERSION` `0.12.0-dev.N` by one (the hook refuses otherwise); docs/tools commits don't. Rebuild the ELF whenever VERSION changes: the app compares the Bay's version exactly.
- ELF: `MSYS_NO_PATHCONV=1 wsl -u root sh /mnt/c/Users/<you>/Documents/Loadout-Test-Scripts/build-elf.sh /mnt/c/repos/loadout-ps2-public`. Host C tests: `make -C ps2 test` inside the ps2dev image (as build-elf.sh runs Docker; `apk add build-base` first) or any Linux `cc`.
- App: reload PATH, `dotnet build Loadout.slnx -c Release` (no Loadout or SpeedTest running from bin), `dotnet test Loadout.slnx -c Release --no-build`. Warnings are errors. Today: 974 tests pass.
- `ps2/` files are LF; C# files keep their line endings. Write edit scripts with the Write tool, not bash heredocs with backslash paths.
- `BayWire.ProtocolVersion` stays `8`. New command numbers: 27 `CONSOLE_INFO`, 28 `PATH_LIST`, 29 `PATH_CLASS`, 30 `PATH_READ`, 31 `PATH_WRITE`, 32 `PATH_COMMIT`, 33 `PATH_MKDIR`, 34 `PATH_DELETE`, 35 `PATH_RENAME`. An old Bay answers them `-ENOSYS`.
- Guard statuses: Never = `-EACCES`, Confirm without the confirmed flag = `-ECANCELED`; both replies carry the reason as NUL-padded text of at most 128 bytes.
- Request layout of every PATH command: `u32 flags` (bit 0 = confirmed) then `path[256]` NUL-padded, then the command's own fields.
- Wire paths: `hdd0:<partition>/<inner path>`, later `mc0:/…`, `mc1:/…`, `mass0:/…`. Segments 1–64 characters of letters, digits, space, `_ . - + ( )`; never `.` or `..`; whole path ≤ 255 bytes. Project 1 writes only inside OPL's partition, plus the launcher config files detection found (Confirm).
- Never, Confirm and Free exactly as the spec's "The never-brick guard" section lists them; matching is case-insensitive.
- Commit messages: no AI attribution or co-author lines (memory rule; it overrides any default). Descriptive messages in the repo's style.
- README follows every user-visible change in the same commit; ReadmeTests pass; every new download is listed in README "What Loadout downloads" and About's DATA. Public text tone: plain, gains first, no alarming words.
- Console steps: one round, planned so one answer settles it; check where the USB stick is (Get-Disk) before any step that needs it; say how many windows/UAC prompts before opening any.

## Review Focus

1. A Never path in another spelling (`HDD0:__System/OSD/osdmain.elf`, `hdd0:__system//osd/x`, a trailing `/`) must still be refused — tests in Task 1.
2. A rename is checked at both ends: a Free file renamed onto a Confirm or Never path, or a Never file renamed away, is refused — tests in Task 1 (classes) and Task 5 (`paths_rename`).
3. Deleting a folder that holds a Never or Confirm file (removing `APPS/OPL` when a launcher starts it, deleting `APPS` itself) takes the strictest class inside it — test in Task 5's PCSX2 check and `paths_delete`'s walk.
4. A launcher config with CRLF, comments, blank values, duplicate keys or `mc?:` paths is parsed, and one that can't be parsed makes every `.ELF`/`.IRX` Confirm, never Free — tests in Task 2.
5. A transfer cut short (connection dropped mid-write, a commit with the wrong size) leaves the old file whole and no `.part` — SpeedTest `--cancel-after` check in Task 6 and the existing `remove_part` pattern in Task 5.

---

### Task 1: The guard's path model and classes (Bay, pure C)

**Files:**
- Create: `ps2/src/guard.h`, `ps2/src/guard.c`
- Create: `ps2/tests/guard_test.c`
- Modify: `ps2/Makefile` (EE_OBJS gains `src/guard.o`; `test:` builds and runs `guard_test` beside `config_test`)

**Interfaces:**
- Produces:
  - `#define GUARD_PATH_MAX 255`, `#define GUARD_REASON_MAX 128`, `#define GUARD_LIST_MAX 64`
  - `enum guard_device { GUARD_HDD, GUARD_MC0, GUARD_MC1, GUARD_MASS };`
  - `struct guard_path { enum guard_device device; char partition[33]; char inner[GUARD_PATH_MAX + 1]; };` — `inner` has no leading or trailing `/`, segments joined by one `/`; `partition` empty except for `GUARD_HDD`.
  - `int guard_parse(const char *text, struct guard_path *out);` — wire form only; `0` or `-EINVAL`.
  - `int guard_format(const struct guard_path *path, char *text, size_t size);` — back to wire form.
  - `enum guard_class { GUARD_FREE = 0, GUARD_CONFIRM = 1, GUARD_NEVER = 2 };`
  - `enum guard_op { GUARD_READ, GUARD_WRITE, GUARD_DELETE, GUARD_MKDIR, GUARD_RENAME_FROM, GUARD_RENAME_TO };`
  - `struct guard_setup { char opl_partition[33]; int apa_jail; int card_multi_install[2]; int card_icon_exploit[2]; int config_unparsed; struct guard_path confirm[GUARD_LIST_MAX]; int confirm_count; struct guard_path never[GUARD_LIST_MAX]; int never_count; struct guard_path configs[16]; int config_count; };` — `configs` are the launcher config files found (writable as Confirm in project 1); `confirm`/`never` come from Task 2's parser.
  - `enum guard_class guard_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op, char *reason, size_t reason_size);` — `GUARD_READ` is always Free except raw places (there are none in the path model).

- [ ] **Step 1: Write the failing tests** in `ps2/tests/guard_test.c` (same style as `config_test.c`: a `check(name, condition)` helper, exit 1 on any failure):
  - `guard_parse("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF")` → device HDD, partition `+OPL`, inner `APPS/wLaunchELF/BOOT.ELF`; `hdd0:+OPL/APPS//x/` → inner `APPS/x`; `..`, `.`, a 65-character segment, a 256-byte path, `hdd0:` with no partition, `mc0:/a,b` → `-EINVAL`.
  - Never, op WRITE, with an empty setup whose `opl_partition` is `+OPL`: `hdd0:__mbr/x`, `HDD0:__System/OSD/osdmain.elf`, `hdd0:__system/fsck/fsck.elf`, `hdd0:__sysconf/FMCB/USBD.IRX`, `hdd0:__sysconf/PS2BBL/x.ELF`, `hdd0:__net/x`, `hdd0:__contents/x`, `hdd0:__linux.4/x`, `hdd0:__.POPS/x`, `hdd0:PP.SLUS-21269.HDL.Bully/x`, `hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf`, `mc0:/BAEXEC-SYSTEM/osdmain.elf`, `mc1:/BIEXEC-SYSTEM/x`, `mc0:/BEEXEC-DVDPLAYER/x`, `mc0:/BADATA-SYSTEM/x`, `mc0:/SYS-CONF/USBD.IRX`, `mc0:/SYS-CONF/FMCBUINST.dat`, `mc0:/OPENTUNA/icon.icn`, `mc0:/BXEXEC-FUNTUNA/x`, `mass0:/RESCUE.ELF` (WRITE creating it), each with a non-empty reason.
  - Project-1 scope: `hdd0:__common/OPL/x` and `mc0:/APPS/x` → Never with reason containing "yet"; `hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF` → Free.
  - Rename ends: RENAME_TO `hdd0:+OPL/APPS/Loadout-Bay/x` → Never; RENAME_FROM `hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf` → Never.
  - Confirm: a setup whose `confirm` holds `hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF` → WRITE, DELETE, RENAME_FROM and RENAME_TO of it are Confirm; a setup whose `configs` holds `hdd0:__sysconf/FMCB/FREEHDB.CNF` → WRITE of it is Confirm (not Never, despite `__sysconf`), MKDIR beside it is Never.
  - `config_unparsed = 1` → `hdd0:+OPL/APPS/X/BOOT.ELF` and `…/A.IRX` Confirm, `…/title.cfg` Free.
  - `card_icon_exploit[0] = 1` → `mc0:/BOOT/BOOT.ELF` Never; `card_multi_install[1] = 1` → any WRITE on `mc1:` Never.
  - `apa_jail = 1` → nothing new for OPL's partition files (the fence is Task 3's).

- [ ] **Step 2: Run** `make -C ps2 test` — Expected: build fails (`guard.h` missing).

- [ ] **Step 3: Implement `guard_parse`, `guard_format` and `guard_classify` in `ps2/src/guard.c`** — rules as static tables of (device, partition pattern, inner prefix) with `strncasecmp`; partition patterns `__linux.*` and `PP.*` by prefix; the strictest rule wins; the reason strings are short plain English (they reach the user in Loadout's warning), e.g. `"Free HDBoot starts the PS2 from this file."`, `"Loadout Bay keeps itself here."`, `"Loadout can't change this place yet."`.

- [ ] **Step 4: Run** `make -C ps2 test` — Expected: `config_test` and `guard_test` pass.

- [ ] **Step 5: Commit** (`ps2/src/guard.*`, `ps2/tests/guard_test.c`, `ps2/Makefile`; no VERSION change: the ELF doesn't call it yet; the hook counts `ps2/` changes as Bay changes, so if it asks for a version step, raise VERSION and rebuild the ELF).

### Task 2: Launcher config parsing (Bay, pure C)

**Files:**
- Create: `ps2/src/launchers.h`, `ps2/src/launchers.c`, `ps2/tests/launchers_test.c`, `ps2/tests/fixtures/` (copy `%USERPROFILE%\Documents\Loadout-Research\console-hacks\sources\ps2bbl\PS2BBL.INI` as `PS2BBL.INI`, plus hand-written `FREEHDB-sample.CNF` in the FMCB format)
- Modify: `ps2/Makefile` (object + test)

**Interfaces:**
- Consumes: Task 1's `struct guard_path`, `struct guard_setup`.
- Produces:
  - `enum launcher_kind { LAUNCHER_FMCB, LAUNCHER_PS2BBL, LAUNCHER_FUNTUNA };` — FMCB covers `FREEMCB.CNF`, `FREEHDB.CNF` and OSDMenu's `OSDMENU.CNF` (same keys).
  - `int launchers_parse(enum launcher_kind kind, const char *text, size_t length, struct guard_setup *setup);` — adds launch targets to `setup->confirm`, driver paths to `setup->never`; returns `0`, or `-EINVAL` after setting `setup->config_unparsed = 1`.
  - `int guard_from_launcher(const char *value, struct guard_path *out, int *both_cards);` (in `guard.c`) — config forms `hdd0:<p>:pfs:/x`, `pfs0:/x` is refused (no partition), `mc?:/x` (sets `*both_cards = 1`), `mc0:/x`, `mass:/x`, `mass0:/x`; special values `$…`, `rom0:…`, `cdrom`, `OSDSYS`, `POWEROFF` → `-ENOENT` (not a file).

- [ ] **Step 1: Write the failing tests** in `launchers_test.c`:
  - FMCB format: `path1_OSDSYS_ITEM_3 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF` → confirm holds `hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF`; `path2_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF` → confirm holds both `mc0:/BOOT/BOOT.ELF` and `mc1:/BOOT/BOOT.ELF`; `LK_Auto_E1 = mass:/APPS/X.ELF` → confirm `mass0:/APPS/X.ELF`; `name_OSDSYS_ITEM_3 = OPL` adds nothing; `arg_OSDSYS_ITEM_3 = …` adds nothing.
  - PS2BBL: the fixture `PS2BBL.INI` → confirm holds `mass0:/APPS/OPNPS2LD.ELF`, `mc0:/APPS/OPNPS2LD.ELF`, `mc1:/OPL/OPNPS2LD.ELF`; `LK_SELECT_E1 = rom0:TESTMODE` and `$CDVD` add nothing; `LOAD_IRX_E1 = mc?:/PS2BBL/USBD.IRX` → never holds both cards' paths.
  - Robustness: CRLF lines, `#` and `;` comments, spaces around `=`, an empty value, a key twice (both kept), a 10 KB file → same results; binary garbage or a file with no `=` at all → `-EINVAL` and `config_unparsed == 1`; FUNTUNA kind → `-EINVAL` and `config_unparsed == 1` (format not known; conservative).
  - More than `GUARD_LIST_MAX` paths → `-EINVAL`, `config_unparsed == 1`.

- [ ] **Step 2: Run** `make -C ps2 test` — Expected: FAIL (missing `launchers.h`).
- [ ] **Step 3: Implement** `launchers_parse` (line-based, keys compared case-insensitively: `path[1-3]_OSDSYS_ITEM_*` and `LK_*_E*` are launch targets, `LOAD_IRX_E*` are drivers) and `guard_from_launcher`.
- [ ] **Step 4: Run** `make -C ps2 test` — Expected: all three test programs pass.
- [ ] **Step 5: Commit.**

### Task 3: APA-Jail fence for game installs, and no raw writes in our driver (Bay)

**Files:**
- Create: `ps2/src/jail.h`, `ps2/src/jail.c`, `ps2/tests/jail_test.c`
- Modify: `ps2/src/install.c` (after the partitions of a new game are made, before the reply), `ps2/third_party/ps2sdk-apa/Makefile` + `src/hdd_fio.c` (compile switch), `ps2/third_party/ps2sdk-apa/README.md`, `docs/bay-protocol.md` (INSTALL_BEGIN's new status), `src/Loadout.Core/Bay/LoadoutBayClient.cs` or `BayWire.cs` (status text), `CHANGELOG.md`, `VERSION`

**Interfaces:**
- Produces:
  - `int jail_parse(const unsigned char sector0[512], unsigned long long *apa_end);` — `0` and `*apa_end = 0` when the disk isn't APA-Jail; `1` and `*apa_end` = first partition-table entry's start + size (512-byte sectors) when it is; `-EINVAL` for the magic without a usable first entry.
  - `int jail_limit(unsigned long long *apa_end);` — reads sector 0 with `fileXioDevctl("hdd0:", HDIOC_READSECTOR, …)` (an `hddAtaTransfer_t` with lba 0, size 1), then `jail_parse`.
  - INSTALL_BEGIN status `-EFBIG` when a part would end past `apa_end`; the partitions just made are removed first. Client text: `"There isn't room in the PS2's part of this disk for this game."`

- [ ] **Step 1: Confirm the layout from PSBBN's own source** (`%USERPROFILE%\Documents\Loadout-Research\console-hacks\sources\psbbn\PSBBN-Installer.sh` and the repo it came from): the magic's bytes and offset (report says `APAJ-A2\0` at 0xE0), the partition table at 0x1BE, entry 1 type 0x17 = the APA area; and whether PSBBN leaves free APA space a new partition could take (does it make a filler partition up to the jail's end?). Write the finding in the handoff; if 0.11.2 users are at risk, tell the owner and propose a 0.11.3 fix on `release/0.11` (don't start it without their yes).
- [ ] **Step 2: Write the failing tests** in `jail_test.c`: a zeroed sector → `0`; the magic plus entry 1 (type 0x17, start 1, size 268435455) → `1`, end 268435456; the magic with entry 1 type 0x07 → `-EINVAL`; an MBR without the magic (type 0x0C) → `0`.
- [ ] **Step 3: Run** `make -C ps2 test` — Expected: FAIL.
- [ ] **Step 4: Implement** `jail.c`; in `install.c`, once the game's parts exist, read each part's first sector (`fileXioIoctl2(fd, HIOCGETPARTSTART, &index, 4, NULL, 0)`) and size (`HIOCGETSIZE`), compare with `jail_limit`'s end, and on a crossing remove the game (as a failed install does) and return `-EFBIG`.
- [ ] **Step 5: Driver switch:** in our `loadout-hdd.irx` build add `APA_LOADOUT_NO_RAW_WRITES`, under which `HDIOC_WRITESECTOR` and `HDIOC_SETOSDMBR` return `-EPERM`; README of the folder lists it as the third difference from ps2sdk.
- [ ] **Step 6: Run** `make -C ps2 test`, VERSION → next dev step, rebuild the ELF, `dotnet build` + `dotnet test` — Expected: all pass. A .NET test: a `FakeLoadoutBay` with `InstallBeginStatus = -27` (EFBIG) gives the new text.
- [ ] **Step 7: Commit** with a changelog Fixed line ("A game is no longer placed past the PS2's part of a PSBBN Definitive (APA-Jail) disk; Loadout says there isn't room instead.").

### Task 4: Setup detection on the console (Bay)

**Files:**
- Create: `ps2/src/setup.h`, `ps2/src/setup.c`
- Modify: `ps2/src/files.c` (expose a read-only mount of any partition through the existing `files_mount_partition(partition, 0)`), `ps2/Makefile`

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces:
  - `int setup_detect(struct guard_setup *setup, char *info, size_t info_size);` — fills the guard's setup and the `CONSOLE_INFO` text (Task 5) as `key=value\n` lines: `romver=`, `hdd_boot=1|0|unknown`, `opl_partition=`, `opl_free=` (bytes), `apa_jail=0|1`, one `launcher=<kind>|<config wire path>` per config found, one `launch=<wire path>` per launch target.
  - `void setup_forget(void);` — drops the cache at the session's end.

- [ ] **Step 1: Prove device access in PCSX2 before relying on it:** a throwaway build of the Bay that lists `mc0:/`, `mc1:/` and `mass0:/` through fileXio at start and shows the count on its status line; run it with `pcsx2-restart.ps1 -Elf`. If `mc0:` isn't reachable through fileXio (MCMAN is a legacy-ioman module), use libmc's `mcGetDir` for card listings instead, and say so in the code comment. Discard the throwaway.
- [ ] **Step 2: Implement `setup_detect`:** `rom0:ROMVER` (first 14 bytes); `hdd_boot` from `sceCdReadConfig` only if libcdvd is already linked, else `unknown`; list partitions (as `games.c` does); mount `__system` and `__sysconf` read-only one at a time and look for each launcher's marker files (report section 3); read every config found on the HDD, both cards (`SYS-CONF/FREEMCB.CNF`, `SYS-CONF/PS2BBL.INI`, `BOOT/CONFIG.INI`, `SYS-CONF/OSDMENU.CNF`, `BOOT/FUNTUNA.CNF`) and the stick (`PS2BBL/CONFIG.INI`, `FREEMCB.CNF`, `FUNTUNA.CNF`), each at most 32 KiB, through `launchers_parse`; card flags from `SYS-CONF/FMCBUINST.dat`/`uninstall.dat` and the icon-exploit folders; `apa_jail` from `jail_limit`; OPL's partition and free space from `files.c`.
- [ ] **Step 3: Check in PCSX2** (its disk has `+OPL`, no launcher on the HDD; its card has whatever PCSX2's card holds): the status-line probe from Step 1 replaced by a SpeedTest call in Task 6; here only `make` must build with no warnings.
- [ ] **Step 4: Commit** (fold into Task 5's VERSION step if the hook asks for one).

### Task 5: The PATH commands, `ELF_SAVE` through the guard, protocol docs (Bay)

**Files:**
- Create: `ps2/src/paths.h`, `ps2/src/paths.c`
- Modify: `ps2/src/control.c` (commands 27–35, `paths_close()` at the session's end next to `files_close()`), `ps2/src/upgrade.c` (`upgrade_save`), `docs/bay-protocol.md` (new section "Paths and the guard", status list), `ps2/Makefile`, `VERSION`

**Interfaces:**
- Consumes: Tasks 1, 2, 4.
- Produces (all return `0` or a negative errno; `reason` filled on `-EACCES`/`-ECANCELED`):
  - `#define PATHS_FLAG_CONFIRMED 0x1u`, `#define PATHS_ENTRY_BYTES 80` (name[68] NUL-padded, `u32` flags bit 0 = folder, `u32` size, `u32` modified as seconds since 2000-01-01 UTC), `#define PATHS_LIST_PAGE 512`
  - `int paths_console_info(u8 *out, u32 *out_length);`
  - `int paths_list(const char *path, u32 first, u8 *out, u32 *total, u32 *count);`
  - `int paths_class(const char *path, u8 *out, u32 *out_length);` — reply: `u32` class, reason[128].
  - `int paths_read(const char *path, u32 offset, u32 length, u8 *out);`
  - `int paths_write(const char *path, u32 flags, u32 offset, const u8 *data, u32 length, char *reason);`
  - `int paths_commit(const char *path, u32 flags, u32 size, char *reason);` — size check, flush, old → `<name>.bak` (replacing an older `.bak`), `.part` → name, PFS sync.
  - `int paths_mkdir(const char *path, u32 flags, char *reason);`
  - `int paths_delete(const char *path, u32 flags, char *reason);` — a folder is walked first and takes the strictest class inside it; a Confirm file is renamed to `.bak` instead of removed; a folder delete of an ordinary app removes its `.bak` files too.
  - `int paths_rename(const char *from, const char *to, u32 flags, char *reason);` — same folder only (`-EXDEV` otherwise), both ends classified.
  - `void paths_close(void);`

- [ ] **Step 1: Implement** `paths.c` on top of `files.c`'s mount helpers (one PFS mount at a time, `pfs0:`; switching partitions unmounts the previous one), `.part` naming and `remove_part` as in `files.c`; every write/delete/mkdir/rename calls `guard_classify` with the session's `setup_detect` result (run lazily at the first PATH command). `-EBUSY` while an install is open, as the file commands.
- [ ] **Step 2: Wire the commands** in `control.c` with the Global Constraints' request layout; replies for `-EACCES`/`-ECANCELED` carry the 128-byte reason.
- [ ] **Step 3: `upgrade_save`** classifies its target (from `config_split_hdd_path` or the `mass` path) with `guard_classify(…, GUARD_WRITE, …)` treating Loadout Bay's own folder as allowed for this caller only, and refuses with `-EPERM` unless the target's file name is `loadout-bay.elf` or its folder is `APPS/Loadout-Bay` in OPL's partition or a `mass` path, and its class (ignoring the Bay-folder rule) is Free.
- [ ] **Step 4: Docs:** `docs/bay-protocol.md` gets the nine commands with their layouts, the classes, statuses and the `CONSOLE_INFO` keys.
- [ ] **Step 5: Build** — VERSION next dev step, ELF rebuilt, `make -C ps2 test` passes, `dotnet build`/`test` pass (no PC change yet).
- [ ] **Step 6: Commit.** Verification on PCSX2 comes in Task 6, which has the client.

### Task 6: Wire, client, fake Bay and SpeedTest (PC); PCSX2 check of Tasks 1–5

**Files:**
- Modify: `src/Loadout.Core/Bay/BayWire.cs` (constants `CommandConsoleInfo = 27` … `CommandPathRename = 35`, `PathFieldBytes = 256`, `PathReasonBytes = 128`, `PathEntryBytes = 80`, `PathListPage = 512`, request builders), `src/Loadout.Core/Bay/LoadoutBayClient.cs`, `tests/Loadout.Tests/Fakes/FakeLoadoutBay.cs`, `tools/Loadout.SpeedTest/Program.cs`, `docs/speed-test.md`
- Create: `tests/Loadout.Tests/Bay/BayPathTests.cs`

**Interfaces:**
- Consumes: the wire layouts of Task 5.
- Produces (namespace `Loadout.Core.Bay`):
  - `public enum BayPathClass { Free = 0, Confirm = 1, Never = 2 }`
  - `public sealed record BayPathEntry(string Name, bool IsFolder, uint Size, DateTime? Modified);`
  - `public sealed record BayLauncher(string Kind, string ConfigPath);`
  - `public sealed record BayConsoleInfo(string RomVersion, bool? HardDiskBoot, string OplPartition, long OplFreeBytes, bool ApaJail, IReadOnlyList<BayLauncher> Launchers, IReadOnlyList<string> LaunchPaths)` with `public static BayConsoleInfo Parse(string text)`.
  - `public sealed class BayGuardException : LoadoutBayException` with `BayPathClass Class` and `string Reason`.
  - `LoadoutBayException.NeedsNewerBay` (bool, init) — set when the Bay answers `-ENOSYS` to a PATH command.
  - `LoadoutBayClient`: `Task<BayConsoleInfo> GetConsoleInfoAsync(CancellationToken ct = default)`, `Task<IReadOnlyList<BayPathEntry>> ListPathAsync(string folder, CancellationToken ct = default)`, `Task<(BayPathClass Class, string Reason)> ClassifyPathAsync(string path, CancellationToken ct = default)`, `Task<byte[]> ReadPathAsync(string path, CancellationToken ct = default)`, `Task WritePathAsync(string path, ReadOnlyMemory<byte> content, bool confirmed, IProgress<long>? progress = null, CancellationToken ct = default)`, `Task MakeFolderAsync(string path, bool confirmed, CancellationToken ct = default)`, `Task DeletePathAsync(string path, bool confirmed, CancellationToken ct = default)`, `Task RenamePathAsync(string from, string to, bool confirmed, CancellationToken ct = default)`.
  - `FakeLoadoutBay`: `Dictionary<string, byte[]> PathFiles`, `HashSet<string> PathFolders`, `Func<string, bool, (int Status, string Reason)> Guard` (path, confirmed → status), `string ConsoleInfo`, `bool KnowsPaths = true` (false → `-ENOSYS`).

- [ ] **Step 1: Write the failing tests** in `BayPathTests.cs`: write then read back 3 chunks + commit; the fake's guard returning `-EACCES` "Loadout Bay keeps itself here." → `BayGuardException` with `Class == Never` and that reason; `-ECANCELED` → `Class == Confirm`; `KnowsPaths = false` → `LoadoutBayException.NeedsNewerBay`; list paging over 600 entries; `BayConsoleInfo.Parse` of a sample with two launchers and `hdd_boot=unknown` → `HardDiskBoot == null`; a path over 255 bytes → `ArgumentException` before sending.
- [ ] **Step 2: Run** `dotnet test --filter BayPathTests` — Expected: FAIL (no such members).
- [ ] **Step 3: Implement** the wire, client methods and fake.
- [ ] **Step 4: Run** the tests — Expected: PASS; whole suite passes.
- [ ] **Step 5: SpeedTest:** `<ip> console`, `<ip> path list <folder>`, `path get <path> <file>`, `path put <file> <path> [--confirmed] [--cancel-after <MB>]`, `path rm <path> [--confirmed]`, `path mkdir <path>`, `path mv <from> <to> [--confirmed]`, `path class <path>`, `<ip> app install <elf> --name <folder> --title <title>` (mkdir, ELF, `title.cfg`); `docs/speed-test.md` rows.
- [ ] **Step 6: PCSX2 check** (close and restart PCSX2 with `opl-bay.ps1`; `SpeedTest 192.168.77.2 bay-update ps2/loadout-bay.elf` saves the new Bay; restore the 14-game disk state afterwards):
  - `console` → `opl_partition=+OPL`, `apa_jail=0`.
  - `path put` a 1.5 MB file to `hdd0:+OPL/APPS/Test/BOOT.ELF`, `path get` it back → same SHA-256; `--cancel-after 1` → no `.part` left, the earlier copy whole.
  - Refused with the reason printed: `path put x hdd0:__mbr/x`, `hdd0:__system/osd/osdmain.elf`, `hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf`, `hdd0:PP.SLUS-20818.HDL.Bionicle/x`, `hdd0:__common/x`; `path mv hdd0:+OPL/APPS/Test/BOOT.ELF hdd0:+OPL/APPS/Loadout-Bay/x` refused.
  - `app install` wLaunchELF (`Documents\PS2-Homebrew-Tools\wLaunchELF\BOOT.ELF`) as `wLaunchELF`, then OPL's Apps tab lists "wLaunchELF" and starts it (screenshot with `cap.ps1`).
  - `path rm hdd0:+OPL/APPS/Test` removes the folder; free space returns (`file space`). `path rm hdd0:+OPL/APPS` is refused as Never (it holds Loadout Bay's folder), and nothing in it is deleted.
  - Power-off safety: after a `path put` session ends, close PCSX2 with `pcsx2-close.ps1` (no shutdown of the Bay), then `pfs.ps1` lists `+OPL` cleanly and the new file is whole; restart with `opl-bay.ps1`.
- [ ] **Step 7: VERSION** next dev step (app change), ELF rebuilt, all tests pass. **Commit.**

### Task 7: Known apps, their releases, and apps on the PS2 (Core)

**Files:**
- Create: `src/Loadout.Core/Apps/KnownApps.cs`, `AppReleases.cs`, `PsApps.cs`, `AppTitleConfig.cs`, `PsElf.cs`, `AppInstaller.cs`
- Create: `src/Loadout.Core/Updates/GitHubReleases.cs` (the JSON/HTTP helpers moved out of `Drives/NhddlRelease.cs`, which then uses them)
- Create: `tests/Loadout.Tests/Apps/` (tests + `ReleaseFixtures/` JSON files saved from the GitHub API for the four apps)
- Modify: `README.md` ("What Loadout downloads"), `src/Loadout.App/ViewModels/AboutViewModel.cs` (DATA line), `tests/Loadout.Tests/Docs/ReadmeTests.cs` if it lists downloads

**Interfaces:**
- Consumes: Task 6's client; `LoaderFileStore` (sha256 → version) for hashes Loadout has seen.
- Produces (namespace `Loadout.Core.Apps`):
  - `public sealed record KnownApp(string Id, string Title, string Folder, string ElfName, string Repository, string? Tag, string AssetPattern);` and `public static class KnownApps { WLaunchElf, Nhddl, Opl12Beta, Opl11; IReadOnlyList<KnownApp> All; KnownApp? ForElfName(string elfName) }` — values: wLaunchELF: repo `ps2homebrew/wLaunchELF`, tag `latest`, asset `BOOT.ELF`, folder `wLaunchELF`; NHDDL: via existing `NhddlPackage`, folder `NHDDL`; OPL 1.2 beta: `ps2homebrew/Open-PS2-Loader`, tag `latest`, asset `*.zip` holding `OPNPS2LD*.ELF`, folder `OPL-1.2-beta`; OPL 1.1: same repo, tag `v1.1.0`, folder `OPL-1.1`. All use ELF names as OPL's Apps tab boots them.
  - `public sealed record AppRelease(KnownApp App, string Version, DateTimeOffset Published, LoaderAsset Asset);` (`Version` = the tag's version, or the publish date `yyyy-MM-dd` for a rolling `latest` build)
  - `public static class AppReleases { Task<AppRelease> LatestAsync(HttpClient http, string clientVersion, KnownApp app, CancellationToken ct); Task<byte[]> DownloadElfAsync(HttpClient http, string clientVersion, AppRelease release, CancellationToken ct); }` — checks the asset's sha256 digest; unzips when needed; stores the ELF's own sha256 → version in `LoaderFileStore`.
  - `public static class PsElf { bool IsPs2Elf(ReadOnlySpan<byte> bytes); }` — ELF magic, 32-bit, little-endian, `e_machine == 8` (MIPS), `e_type == 2` (EXEC).
  - `public static class AppTitleConfig { string Write(string title, string boot); (string Title, string Boot)? Read(string text); }` — LF lines `title=…`, `boot=…`, as `BayUpgrade.HardDiskTitleConfig`.
  - `public sealed record PsApp(string Folder, string Title, string Boot, long Size, string? Sha256, KnownApp? Known, string? Version, bool HasBackup, bool IsLoadoutBay, IReadOnlyList<string> StartedBy);` (`StartedBy` = launcher kinds whose config names this ELF)
  - `public static class PsApps { Task<IReadOnlyList<PsApp>> ReadAsync(LoadoutBayClient bay, BayConsoleInfo info, LoaderFileStore hashes, CancellationToken ct); }`
  - `public sealed record AppInstallPlan(string Folder, string ElfName, bool Replaces, bool InstallBeside, BayPathClass Class, string Reason, long Needed, long Free, IReadOnlyList<string> BackupsThatWouldFit);`
  - `public static class AppInstaller { AppInstallPlan Plan(IReadOnlyList<PsApp> apps, BayConsoleInfo info, KnownApp? app, string title, long elfBytes, bool bayHasLauncherEntry); Task InstallAsync(LoadoutBayClient bay, AppInstallPlan plan, byte[] elf, string title, bool confirmed, IProgress<long>? progress, CancellationToken ct); Task RestoreAsync(LoadoutBayClient bay, PsApp app, bool confirmed, CancellationToken ct); Task RemoveAsync(LoadoutBayClient bay, PsApp app, bool confirmed, CancellationToken ct); }`

- [ ] **Step 1: Write the failing tests:**
  - `AppReleases` against the saved fixtures: wLaunchELF `latest` → Version `2026-11-17`, asset `BOOT.ELF` 497,908 bytes with its digest; OPL `latest` zip picks the ELF; a release without a digest → refused with a plain message.
  - `PsElf`: wLaunchELF's first 52 bytes → true; a Windows PE, a text file, a 64-bit ELF → false.
  - `AppTitleConfig.Read("title=wLaunchELF\nboot=BOOT.ELF\n")` and with CRLF, missing `boot=` → null.
  - `AppInstaller.Plan`: new app fits → Free, folder `wLaunchELF`; 0.5 MB needed with 0.4 MB free and a 1.3 MB `OPNPS2LD.ELF.bak` → `BackupsThatWouldFit` names it; the launcher's OPL (`StartedBy` non-empty) with `bayHasLauncherEntry == false` → `InstallBeside == true`, folder `OPL-1.2-beta`; with `true` → `Replaces == true`, `Class == Confirm`; Loadout Bay's folder → refused (`ArgumentException`).
  - `InstallAsync` with `FakeLoadoutBay`: folder made, ELF and `title.cfg` written, Confirm path without `confirmed` → `BayGuardException`; `RestoreAsync` renames `.bak` back; `RemoveAsync` deletes the folder.
- [ ] **Step 2: Run** — Expected: FAIL. **Step 3: Implement.** **Step 4: Run** — Expected: PASS (whole suite).
- [ ] **Step 5: README** "What Loadout downloads" gains wLaunchELF and OPL from their GitHub releases (only when the Apps page asks); About's DATA line likewise; ReadmeTests pass.
- [ ] **Step 6: VERSION** step, build, tests. **Commit.**

### Task 8: Loadout Bay's own launcher entry (Core)

**Files:**
- Create: `src/Loadout.Core/Apps/LauncherConfigs.cs`, `tests/Loadout.Tests/Apps/LauncherConfigsTests.cs` (+ fixtures: an FMCB-format CNF, the PS2BBL sample)

**Interfaces:**
- Consumes: Task 6's `BayConsoleInfo.Launchers`, `ReadPathAsync`, `WritePathAsync`.
- Produces:
  - `public static class LauncherConfigs { string? BayEntryPath(BayConsoleInfo info); bool HasBayEntry(string kind, string text, string bayPath); (string Text, string Where)? AddBayEntry(string kind, string text, string bayPath); }`
  - FMCB kind (Free HDBoot, FreeMcBoot, OSDMenu): appends `name_OSDSYS_ITEM_<n> = Loadout Bay` and `path1_OSDSYS_ITEM_<n> = <bay path>` for the first `n` no `name_`/`path?_` key uses, keeping every other byte and the file's line ending; `Where` = "Loadout Bay in the menu".
  - PS2BBL kind: binds the first key of `L2, R2, L1, L3, R3` with no `LK_<key>_E1`: `LK_<key>_E1 = <bay path>`; `Where` = "hold L2 while the PS2 starts" (the key used).
  - Bay path in launcher form: `hdd0:<OPL partition>:pfs:/APPS/Loadout-Bay/loadout-bay.elf`. Card-based launchers get an entry only if their config already names some `hdd0:` path (proof they start from the hard disk); else `AddBayEntry` returns null.
- [ ] **Step 1: Failing tests:** add to an FMCB config with items 1–4 → item 5 added, CRLF kept, the rest byte-identical; existing entry → `HasBayEntry` true and nothing added; PS2BBL sample (L2 free) → `LK_L2_E1`; a card config without `hdd0:` → null.
- [ ] **Step 2–4:** Run (FAIL), implement, run (PASS).
- [ ] **Step 5: Commit** (with Task 9's VERSION step if the hook asks).

### Task 9: The Apps page (App)

**Files:**
- Create: `src/Loadout.App/ViewModels/AppsViewModel.cs`, `tests/Loadout.Tests/App/AppsViewModelTests.cs` if the app's view models are tested there (follow `InstalledGamesViewModel`'s tests if any; else Core-level tests cover the rules)
- Modify: `src/Loadout.App/ViewModels/MainViewModel.cs` (construct like `ArtworkViewModel`, with `() => Settings.Host`, `confirm`, `choose`, `log`, `() => Settings.CheckForUpdates`; `Pages`: Apps = 5, Settings 6, Logs 7, About 8), `src/Loadout.App/ViewModels/NavPage.cs` (doc comment "1 to 8"), `src/Loadout.App/Views/MainWindow.xaml` (DataTemplate for `AppsViewModel`), `README.md` (new "Manage apps on the PS2" paragraph under the feature list; Get started/Docs as needed), `CHANGELOG.md`, `VERSION`

**Interfaces:**
- Consumes: Tasks 6–8.
- Produces: `public sealed class AppsViewModel : ObservableObject` with `Apps` (ObservableCollection of row view models), `Available` (known apps not installed, with `Install` commands), `AddFromFileCommand`, `RefreshCommand` (F5), `FreeLine`, `BayEntryOffer` (text + `AddBayEntryCommand`), per-row `UpdateCommand`, `RestoreCommand`, `RemoveCommand`.

- [ ] **Step 1: Page states:** not connected → "Connect to see the PS2's apps" + Connect; `NeedsNewerBay` → "Loadout Bay on the PS2 is older and can't list apps. Connect to update it." (the existing Bay-update offer does the rest).
- [ ] **Step 2: Rows** "APPS ON THE PS2": title, version (or "unknown version"), size, "started by Free HDBoot" when `StartedBy` is non-empty; Loadout Bay with no Remove; Update… shown when the update check is on and a newer release exists or the hash differs from the latest; Restore previous version… when `HasBackup`.
- [ ] **Step 3: Modals** through `confirm` with `Question(…, Kind: QuestionKind.Warn, Destructive: true)` for every Confirm plan: body = the Bay's reason + what may stop working (the launcher entry named) + "The old file is kept, and Restore previous version puts it back."; Remove of an ordinary app: plain question saying it is deleted for good; room refusal: "OPL's partition has X free; this needs Y." plus, when `BackupsThatWouldFit` is non-empty, a second question offering to delete those backups (named).
- [ ] **Step 4: Bay entry offer** when `BayEntryPath` is non-null and no launcher has the entry: line "Loadout Bay isn't in Free HDBoot's menu. Add it…" → Warn modal naming the file changed and that a backup is kept → read, `AddBayEntry`, write with `confirmed: true`.
- [ ] **Step 5: Add an app from a file…:** file dialog (`.elf`), `PsElf.IsPs2Elf` else a message, title via `QuestionText("TITLE", <file name without extension>, 64)`, folder = title made path-safe, then the same plan/install path.
- [ ] **Step 6: GUI check on a test copy** against PCSX2 (`test-copy-real.ps1 -Address 192.168.77.2`, one Loadout window): list shows Loadout Bay (no Remove) and wLaunchELF from Task 6; Remove wLaunchELF, install it again from Get more (download), Restore after an update; the Confirm modal: give PCSX2 a folder memory card (as `Loadout-Test-Scripts\opl-settings-repro\rig.ps1` does) holding `SYS-CONF/FREEMCB.CNF` with `path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL-1.1/OPNPS2LD.ELF` (written on the PC, not by the Bay), install OPL 1.1 from Get more, then Update it: the Warn modal names FreeMcBoot's entry, Cancel changes nothing, Confirm keeps a `.bak`; Restore previous version puts it back; room question with a filler in `+OPL/ART`. Put PCSX2's own memory card setting back afterwards. Screenshots in the scratchpad; close and delete the copy.
- [ ] **Step 7: README + changelog** (Added: the Apps page, the Bay's launcher entry, the guard in plain words: "Loadout never changes the files a PS2 starts from"); ReadmeTests pass; VERSION step; build; tests. **Commit.**

### Task 10: The owner's console, one round

**Files:** none in the repo, apart from `tests/Loadout.Tests/Apps/` gaining the owner's `FREEHDB.CNF` as a fixture (read-only copy) and the handoff notes.

- [ ] **Step 1: Before asking anything:** the Bay is running on the console (the owner says so); +OPL free space (`SpeedTest 10.10.0.43 file space`) leaves room for the Bay save (its `.bak` counts) and wLaunchELF (0.5 MB); check where the USB stick is (Get-Disk) though this round doesn't need it.
- [ ] **Step 2:** `SpeedTest 10.10.0.43 bay-update ps2/loadout-bay.elf` (saved; the old Bay becomes `.bak`); `SpeedTest 10.10.0.43 console` → record the launchers found; `path get hdd0:__sysconf/FMCB/FREEHDB.CNF` → save as a test fixture, re-run Task 8's tests with it.
- [ ] **Step 3:** ask the owner (menu) for the yes to two changes: install wLaunchELF as an app, and add "Loadout Bay" to Free HDBoot's menu (backup of `FREEHDB.CNF` kept). Then do both from a test copy of the app (its Connect doesn't send a Bay: the console already has this build).
- [ ] **Step 4:** one console step for the owner, one answer: restart the PS2 → Free HDBoot's menu shows "Loadout Bay" → start it (Bay screen) → from OPL's Apps tab, wLaunchELF starts. Answer options: all three worked / which one didn't.
- [ ] **Step 5:** handoff: what the console showed; README's prerelease line if it should say so (docs commit).

### Task 11: Wrap-up

- [ ] Whole-README read against the changelog's Unreleased section (memory readme-check); ReadmeTests; `make -C ps2 test`; full `dotnet test`.
- [ ] Ask the owner before pushing `next` (it is then many commits ahead).
- [ ] Handoff: what's done, the PSBBN finding from Task 3, open items for projects 2–4.
