// What the console is set up with: its launchers, their settings files and what those start, OPL's
// partition, and whether the disk is APA-Jail. The guard (guard.h) takes its setup from here, and
// CONSOLE_INFO tells Loadout the same.
//
// The setup is found at the first path command of a connection and kept until setup_forget at its end,
// so a memory card or USB stick changed meanwhile is seen at the next connection. Everything is read,
// nothing written: the hard disk's partitions (__system, __sysconf, __common, OPL's) are mounted read-only.
//
// A place that should hold files but can't be read (a partition that doesn't mount, a folder a listing
// showed that doesn't open, a listing that stops on an error) might hold any config, so it makes the setup
// unparsed: never Free.
//
// setup_files, setup_take, setup_take_start, setup_opl_unknown, setup_common_listed, setup_partitions, setup_console_id,
// setup_clock_seconds, setup_format_info, setup_read_length, setup_place, setup_listed and setup_subfolder are
// pure C, tested on the PC (`make -C ps2 test`).

#ifndef SETUP_H
#define SETUP_H

#include "guard.h"
#include "launchers.h"
#include "oplrec.h"
#include "parts.h"

#include <stddef.h>

// A launcher config bigger than this is not read: the guard counts it as one it couldn't parse.
#define SETUP_CONFIG_MAX_BYTES (32 * 1024)
// ROMVER's first 14 bytes: version, region letter, type and date, such as "0220EC20060210".
#define SETUP_ROMVER_BYTES 14
// Room for every config and marker setup_files lists, on every device. The guard lists every config found.
#define SETUP_FOUND_MAX 32
_Static_assert(GUARD_CONFIG_MAX >= SETUP_FOUND_MAX, "The guard must list every launcher config setup_detect finds.");
_Static_assert(SETUP_FOUND_MAX <= 32, "setup_found's launch_by has one bit per launcher config.");
// The longest CONSOLE_INFO text setup_detect makes, its NUL included: UMCS's menus on both cards with Free HDBoot's
// and PS2BBL's take 43 KB with every pair told (setup_test), and a longer text leaves things out
// (setup_format_info). control.c's reply has room for it.
#define SETUP_INFO_MAX (64 * 1024)

enum setup_role
{
    SETUP_CONFIG,        // a launcher's settings file: read, parsed, and writable as Confirm
    SETUP_MULTI_INSTALL, // a FreeMcBoot multi-install's record: its folders, root files and OPL's settings are Never
    SETUP_ICON_EXPLOIT,  // an icon exploit (OpenTuna's forks, Fortuna, ProtoPwn): the card's BOOT folder is Never
    SETUP_OPENTUNA,      // the original OpenTuna's folder: an icon exploit that starts APPS/ULE.ELF or APPS/OPNPS2LD.ELF
    SETUP_SYSTEM_UPDATE, // a card's system-update folder (B?EXEC-SYSTEM): the card's BOOT/BOOT.ELF is Never
    SETUP_MARKER         // a file or folder that shows how the console starts, told to Loadout only
};

// A file or folder setup_detect looks for, by name in any case, in folder (no leading or trailing '/',
// empty for the device's root) of partition (on the hard disk; empty elsewhere).
struct setup_file
{
    const char *partition;
    const char *folder;
    const char *name;
    enum setup_role role;
    const char *kind;          // SETUP_CONFIG: its format on the wire: fmcb, ps2bbl, osdmbr or funtuna
    enum launcher_kind parser; // SETUP_CONFIG: how launchers_parse reads it
};

// The console's ID CONSOLE_INFO tells, in hex: the drive controller's i.LINK ID (8 bytes), or the network adapter's MAC
// (6 bytes).
#define SETUP_CONSOLE_ID_BYTES 16

// What setup_detect found that the guard doesn't keep, for the CONSOLE_INFO text.
struct setup_found
{
    char romver[SETUP_ROMVER_BYTES + 1]; // empty when ROMVER couldn't be read
    char console_id[SETUP_CONSOLE_ID_BYTES + 1]; // setup_console_id's; empty when not known
    const char *bay_start; // upgrade_started_word's; NULL when not known
    unsigned int bay_started;                    // setup_clock_seconds when Loadout Bay started; 0 when not known
    int apa_held;          // whether the hard disk's driver holds a change of the partition list (LOADOUT_HDD_WAITS) as asked
    unsigned int iop_free; // the IOP's largest free block as CONSOLE_INFO is asked (setup_iop_free_of); 0 not known
    int hdd_boot;                        // the hard-disk-boot flag: 1, 0, or -1 when not known
    unsigned long long opl_free;         // free bytes in OPL's partition
    unsigned long long apa_limit;        // where new partitions must end (setup_apa_limit), 0 for anywhere
    int apa_past_limit;                  // a partition already ends past apa_limit
    char bay[GUARD_PATH_MAX + 1];        // Loadout Bay's start path in wire form (setup_take_start); empty when not known
    int launcher_count;
    const char *launcher_kinds[SETUP_FOUND_MAX];
    struct guard_path launchers[SETUP_FOUND_MAX];
    unsigned int launch_by[GUARD_LIST_MAX]; // bit n of launch_by[i]: launchers[n] names the guard's confirm[i]
    char opl_info[OPLREC_INFO_BYTES]; // the lines of OPL's move (oplrec_info), empty without a hard disk
    int marker_count;
    struct guard_path markers[SETUP_FOUND_MAX];
};

// The files to look for on a device (both memory cards share a list). Entries of one partition and folder
// come together, so each folder is listed once. Never NULL; *count is 0 for an unknown device.
const struct setup_file *setup_files(enum guard_device device, size_t *count);

// Takes one file found on device under the name it has there: a config is added to setup->configs and
// found->launchers and parsed from text (length bytes; a negative length is a read that failed, and a read
// failure or a file over SETUP_CONFIG_MAX_BYTES sets setup->config_unparsed), and each launch target it names
// gets the config's bit in found->launch_by; a card's multi-install record and icon-exploit folders set the
// card's flag, and so does a card's system-update folder; every file but a config is a marker. 0, or -EINVAL when
// the name makes no path.
int setup_take(const struct setup_file *file, enum guard_device device, const char *name, const char *text,
               long length, struct guard_setup *setup, struct setup_found *found);

// Takes Loadout Bay's start path, its argv[0], into found->bay in wire form: on the hard disk (any form
// config_split_hdd_path takes, wLaunchELF's joined one too), the stick (mass:, mass0:) or a memory card (mc0:, mc1:).
// Empty for any other device, no file, or a name the wire form can't carry. A copy that Loadout sent and that runs
// from memory has the start path of the copy that started it. The guard's setup->bay is the same path, with
// setup->bay_known 1, or 0 when found->bay is empty. setup->bay_unknown is 1 when it is empty for a start path on the hard
// disk ("hdd" or "pfs", in any case): the guard then lets no partition be removed. setup->bay_unsure is 1 when it is empty and
// the start path isn't one of a device off the hard disk either (mass and usb with a number or none, mc0, mc1, host, cdrom,
// rom): there is none, or it names no device or another one. The guard then keeps the partitions launchers start files from.
void setup_take_start(const char *start_path, struct setup_found *found, struct guard_setup *setup);

// Whether OPL's partition can't be known for sure (guard_setup's opl_unknown), from what setup_detect met: listed, whether
// the hard disk's list of partitions showed __common (1 also when the list couldn't be read whole); found and partition,
// files_opl_partition's result and the name it gave; and mount, open, read, size and named, its files_opl_read. 1 when
// __common is listed and didn't mount; when its OPL/conf_hdd.cfg didn't open, but for -ENOENT (there is none); when its
// read failed, or gave fewer bytes than the file has (cut short, or longer than Loadout Bay reads); when the file, read as
// OPL reads it (config_opl_partition), names no partition, so OPL uses none, or OPL's own reading of it isn't sure
// (named < 0); or when it names a partition Loadout Bay won't use: one files.c refuses (found < 0; -EBUSY too, as
// nothing was read) or one the guard never changes (guard_never_place). Else 0, OPL's partition as OPL itself finds it:
// +OPL also when __common isn't there or holds no conf_hdd.cfg.
int setup_opl_unknown(int listed, int found, const char *partition, int mount, int open, int read, int size, int named);

// Whether the hard disk has __common, where OPL finds its partition, for all Loadout Bay knows: seen in the disk's list of
// partitions, or status, the list's open or its last read, is an error, so the list couldn't be read whole.
int setup_common_listed(int seen, int status);

// Which of the count files' partitions the hard disk's list, open at its start, has as main partitions: bit i for
// files[i]'s, the first 32. *common is setup_common_listed's. The list is read through parts_next, so a partition without a
// name isn't its end. One that can't be read to its end, a list that goes round too, may have missed a partition that holds
// a launcher's settings, so it sets setup->config_unparsed.
unsigned setup_partitions(struct parts_list *list, const struct setup_file *files, size_t count, struct guard_setup *setup,
                          int *common);

// The console's ID for CONSOLE_INFO into out (SETUP_CONSOLE_ID_BYTES + 1 bytes): the i.LINK ID's 8 bytes as 16
// upper-case hex digits when ilink_read, else the MAC's 6 as 12 when mac_read, else empty. An ID of only zeros or only
// 0xFF bytes identifies nothing, so it is passed over.
void setup_console_id(const unsigned char ilink[8], int ilink_read, const unsigned char mac[6], int mac_read, char *out);

// The i.LINK ID for setup_console_id, asked of the drive controller with read (nonzero when it gave one) up to
// SETUP_ILINK_TRIES times, pause between two of them, until it gives one that identifies the PS2: a PS2 known by its MAC
// after one read that failed would be another one to Loadout. Nonzero when it did.
#define SETUP_ILINK_TRIES 3
int setup_read_ilink(int (*read)(unsigned char ilink[8]), void (*pause)(void), unsigned char ilink[8]);

// The PS2 clock's time as sceCdReadClock gives it (stat, second, minute, hour, pad, day, month, year, in BCD but the stat
// and the pad; the old CDVDMAN leaves the month's top bit set), in seconds since 2000-01-01 00:00 as the clock keeps it,
// in Japan's time: no zone is taken off, as bay_started is only compared with itself. 0 when the clock says it stopped or
// failed (its stat), or the time isn't a date.
unsigned int setup_clock_seconds(const unsigned char clock[8]);

// The IOP's memory, 2 MiB: no free block is larger.
#define SETUP_IOP_BYTES (2u * 1024u * 1024u)

// The largest free block of the IOP's memory as the USB stick's FAT driver tells it (LOADOUT_FATFS_IOP_FREE: sysmem's
// QueryMaxFreeMemSize, which takes nothing), status being its devctl's and reply its 4 bytes when status is 0: 0, not known,
// when it didn't answer, as when the stick's drivers didn't load; nothing is asked of the IOP's heap in its place. Measured
// on a real PS2: 360 KB with Loadout Bay running, 104 KB once its 256 KB disk buffer is
// taken.
unsigned int setup_iop_free_of(int status, const unsigned char *reply);

// The CONSOLE_INFO text, one key=value line each: romver=, hdd_boot=1|0|unknown, opl_partition=, opl_free=
// (bytes), apa_jail=0|1, apa_limit=<sectors> (where new partitions must end, 0 for anywhere), apa_past_limit=0|1
// (a partition already ends past it), config_unparsed=0|1 (a launcher's settings couldn't be read, so every ELF and
// IRX may start the PS2), bay=<Loadout Bay's start path> (empty when not known), console_id=<setup_console_id's>,
// bay_started=<seconds>, bay_start=<upgrade_started_word's> and iop_free=<bytes> (each left out when not known), apa_held=1 (only while the
// hard disk's driver holds a change of the partition list), then launcher=<kind>|<config path>
// per config found, then oplrec_info's lines as they are, launch=<path> per launch target, launch_by=<config path>|<target path> per config that names a
// target, and marker=<path> per marker, paths in wire form. The launch_by= lines are told only when all of them
// fit in size; without them Loadout counts every launcher, as with a Loadout Bay before them. When the launch=
// lines don't fit either, they are left out too and config_unparsed=1 is told, so Loadout treats every file as one
// a launcher may start. Returns its length, or -ENOSPC when size is too small for the rest.
int setup_format_info(const struct setup_found *found, const struct guard_setup *setup, char *info, size_t size);

// The length setup_take takes for a config read into SETUP_CONFIG_MAX_BYTES + 1 bytes: read, the bytes that came or a
// negative errno, against size, the file's by a seek to its end (or its errno). fileXio gives a read that the device's
// driver failed partway, on an unreadable page or a dirty contact, as the bytes so far with no error, so a file that
// came short of its size is -EIO: the rest may start any ELF. One of more than SETUP_CONFIG_MAX_BYTES isn't read to
// its end.
long setup_read_length(long read, long size);

enum setup_place
{
    SETUP_ABSENT,    // not there, so it holds nothing
    SETUP_LISTED,    // opened, and its listing is read
    SETUP_UNREADABLE // there, or it should be, but it can't be read: setup->config_unparsed is set
};

// What opening or mounting a place to look through means, from status, the open's or mount's result.
// expected says the place should be there: the listing above it showed it, or the disk is ready. Only a
// memory card's or the stick's root, which may have no card or stick behind it, is not expected; whatever
// the error, a place that is expected and doesn't open is unreadable (MCMAN's own codes are not errnos).
enum setup_place setup_place(int expected, int status);

// What the listing of a place that opened means, from last_read, its last read's result: 0 is its end (listed); a read
// that fails, part-way or at once, may have missed a config, so the place is unreadable, wherever it is.
enum setup_place setup_listed(int last_read);

// Whether name, from a listing on device, is a list's list_name: in any case, and on a memory card also without the dots
// and spaces it ends in (guard_bare_length), as the guard judges a card's names in that form too, so BAEXEC-SYSTEM. or
// SYS-CONF with a space after it is the list's.
int setup_name_is(enum guard_device device, const char *name, const char *list_name);

// The subfolder of [first, last) that name, from a listing of device's or a partition's root, is (setup_name_is), in the
// list's spelling, or NULL. Only subfolders a root listing shows are opened.
const char *setup_subfolder(enum guard_device device, const struct setup_file *first, const struct setup_file *last,
                            const char *name);

// Fills setup and the CONSOLE_INFO text (NUL-terminated), finding them on the first call after setup_forget.
// setup is about 180 KB: keep it static, not on a thread's stack. 0; -EBUSY while an install has the disk
// (nothing is kept, so the next call looks again); -ENOSPC when info_size is too small for the text.
int setup_detect(struct guard_setup *setup, char *info, size_t info_size);

// The CONSOLE_INFO text (NUL-terminated) of the setup setup_detect found, with iop_free as the USB stick's FAT driver tells
// it now (LOADOUT_FATFS_IOP_FREE, setup_iop_free_of): it is measured only for CONSOLE_INFO, never as the setup is read for
// another command, and left out when the driver didn't load. 0; -ENODEV when the setup isn't known; -ENOSPC when size is
// too small for the text.
int setup_console_info(char *info, size_t size);

// Drops what setup_detect found, at the end of a connection.
void setup_forget(void);

// The console's ID (setup_console_id) and the clock's time when Loadout Bay started (setup_clock_seconds), which main.c
// reads as it starts, for every CONSOLE_INFO text from then on.
void setup_set_console(const char *console_id, unsigned int bay_started);

// Whether a memory card's driver's status, of a read inside a card whose root opened, says that another card is there, or
// none. MCMAN's own codes come through fileXio as they are: -1 (another card was put in since it last looked), -10 to -14
// (no card; -14 the PlayStation card's probe), and -4 (nothing there) only as the answer of an open (open: fileXioDopen or
// fileXioOpen) of a folder or file the card's own listing just showed, as after an open that used up the -1. Every other
// failure is the same card, as on a damaged card: -4 from a folder's or a file's read, -21 (a page that can't be read),
// -42 to -48 (the repair of a cut write), -70 and -71 (a bad folder cluster), and iomanX's own -19 (-ENODEV, no driver
// for the device); the read fails as before, the setup unparsed.
int setup_card_moved(int status, int open);

// Whether a read of memory card slot (0 or 1) by the last detect, since the last setup_forget, said that another card is
// there, or none: MCMAN's -1, which it tells only once, or another answer inside the card's root (setup_card_moved).
// paths.c takes it as the slot's swap sign.
int setup_card_changed(int slot);

// Where new partitions must end on the hard disk (jail_fence), 0 for anywhere: sector 0's APA-Jail area, and the
// files in __system that show Sony's 28-bit software reads the disk, HDD-OSD's checked by their SHA-256 against
// the copies known to be 48-bit; none when that end is at or past the disk's end. Everything is read only. Found once
// a run of Loadout Bay, as nothing changes them under it, unless something couldn't be read (the disk's size too);
// while an install has the disk, the limit last found. 0 and *limit, with *jail (when not NULL) 1 on an APA-Jail disk;
// -EFBIG for an APA-Jail mark with no APA area to read (no place is known to be safe), -EIO when sector 0 can't be
// read.
int setup_apa_limit(unsigned long long *limit, int *jail);

#endif
