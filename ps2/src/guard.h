// The never-brick guard's path model and classes. Pure C, tested on the PC (`make -C ps2 test`).
//
// Every path a command names is parsed into a guard_path and sorted into Free, Confirm or Never
// before anything touches the disk. The rules are over places (which boot chain uses them), not a
// list of products, so a console hacked in a way we don't know is still protected where it counts.

#ifndef GUARD_H
#define GUARD_H

#include <stddef.h>

#define GUARD_PATH_MAX 255   // the whole path text, as the design says
#define GUARD_REASON_MAX 128 // room for a reason that reaches the user in Loadout's warning
// The files the launchers start: UMCS's card settings alone name 208 with both cards counted, and with Free HDBoot's
// on the disk, PS2BBL's on the stick, FunTuna's and PS2BBL 1.2.0's on a card 241 (launchers_test). Each takes 296
// bytes of the EE's memory, in two copies (setup.c's and paths.c's).
#define GUARD_LIST_MAX 512
// The drivers the launchers load before anything else (PS2BBL's LOAD_IRX_E<n>): a few at most.
#define GUARD_DRIVER_MAX 64
// Every launcher settings file setup.c can find (SETUP_FOUND_MAX): today 4 on the disk, 7 on each card, 4 on the stick.
#define GUARD_CONFIG_MAX 32

enum guard_device
{
    GUARD_HDD,
    GUARD_MC0,
    GUARD_MC1,
    GUARD_MASS
};

// inner has no leading or trailing '/', segments joined by one '/'; partition is empty except for GUARD_HDD. wild is 1
// only in a form guard_forms makes for the USB stick, where a '?' in inner stands for any one character of a name.
struct guard_path
{
    enum guard_device device;
    char partition[33];
    char inner[GUARD_PATH_MAX + 1];
    char wild;
};

enum guard_class
{
    GUARD_FREE = 0,
    GUARD_CONFIRM = 1,
    GUARD_NEVER = 2
};

enum guard_op
{
    GUARD_READ,
    GUARD_WRITE,
    GUARD_DELETE,
    GUARD_MKDIR,
    GUARD_RENAME_FROM,
    GUARD_RENAME_TO
};

// The settings file Loadout Bay reads beside its own file (config.h's CONFIG_FILE_NAME).
#define GUARD_BAY_CONFIG "loadout-bay.cfg"

// What the setup detection found on the console. confirm and never come from the launcher config
// parser; configs are the launcher config files found (writable as Confirm).
struct guard_setup
{
    char opl_partition[33];
    // OPL's partition couldn't be known for sure (setup_opl_unknown): __common is on the disk and didn't mount, or its
    // OPL/conf_hdd.cfg is there and couldn't be read whole, or names a partition Loadout Bay won't use. opl_partition is
    // then OPL's own choice without the file, +OPL, or the name the file gives, or empty; a change in any partition but
    // that one is at least Confirm, as it is while opl_partition is empty.
    int opl_unknown;
    // Loadout Bay's start path (setup.c's bay=, setup_take_start), when bay_known: that file and the loadout-bay.cfg
    // beside it are Confirm, and so is deleting or renaming a folder that holds them.
    struct guard_path bay;
    int bay_known;
    // Loadout Bay was started from the hard disk, but its start path doesn't say from which partition's file in a form the
    // guard takes (setup_take_start): any partition may be the one it runs from.
    int bay_unknown;
    // Loadout Bay's start path tells no place at all: there is none, it names no device, or one Loadout Bay doesn't know
    // (setup_take_start). Loadout Bay may then be any file a launcher starts, on the hard disk too.
    int bay_unsure;
    int apa_jail;
    int card_multi_install[2];
    int card_icon_exploit[2];
    int card_opentuna[2]; // the original OpenTuna's folder: its payload starts APPS/ULE.ELF or APPS/OPNPS2LD.ELF
    // a system-update folder (B?EXEC-SYSTEM): DEV1 modchips and LoadBOOTer start the card's BOOT/BOOT.ELF, with no
    // icon exploit on the card, and LoadBOOTer can't be told from FreeMcBoot
    int card_system_update[2];
    int config_unparsed;
    struct guard_path confirm[GUARD_LIST_MAX];
    int confirm_count;
    struct guard_path never[GUARD_DRIVER_MAX];
    int never_count;
    struct guard_path configs[GUARD_CONFIG_MAX];
    int config_count;
};

// Wire form only: hdd0:<partition>/<path>, mc0:/..., mc1:/..., mass0:/... (device in any case).
// Returns 0, or -EINVAL for anything else (empty or odd segments, "." and "..", a segment that ends in '.' or a
// space, which FatFs would drop, too long, a partition guard_partition_exact refuses).
int guard_parse(const char *text, struct guard_path *out);

// Whether the hard disk's driver reads name as the partition of that very name. The vendored driver
// (third_party/ps2sdk-apa/src/hdd_fio.c, fioGetInput) gets all after "hdd0:" from iomanX, skips the spaces before a name,
// ends the name at the first ',' (a password, a size and a type follow), refuses an empty name or one over 32 bytes,
// and keeps every other byte as it is: no case folded, a space after it kept, and apa.c's apaFindPartition compares the
// 32 bytes with memcmp. So 1 to 32 bytes, the first not a space and none a ','; NULL is none. guard_parse and
// guard_decode take no other partition, files_mount_partition mounts no other.
int guard_partition_exact(const char *name);

// Back to wire form, device in its canonical case. 0, or -ENOSPC when size is too small.
int guard_format(const struct guard_path *path, char *text, size_t size);

// Whether c may be in a segment: letters, digits, space and _ . - + ( ).
int guard_char_ok(char c);

// Whether name is one segment as guard_parse takes it: 1 to 64 such characters, not "." or "..", not ending in
// '.' or a space.
int guard_name_ok(const char *name);

// The wire form of an existing name (docs/bay-protocol.md, "Paths and the guard"): guard_parse's form, where a segment
// may also carry any byte as %XX (two hex digits, in either case). out holds the bytes. A segment decodes to 1 to 255
// bytes (the partition to 1 to 32 that guard_partition_exact takes: no ',', the start of its password, and no space
// first, which the disk's driver skips), with no NUL
// and no '/', not "." or "..", and off a memory card not ending in '.' or a space, which FatFs would drop (a card's driver
// keeps them, as real saves have such names, so there only a name of nothing but dots and spaces is refused, which would
// be "." or "..", or no name, if the driver dropped them); on a
// memory card or the USB stick also with none of ? * " < > | \ and no byte below 0x20, which their drivers read as
// patterns or refuse, and on the stick no ':' (a card's driver keeps one inside a name, as games make such files; the
// device's own ':' comes before the name). The whole text is at most GUARD_PATH_MAX bytes. *last_escaped (when not NULL) is 1 when the last
// name of inner carries an escape. 0, or -EINVAL.
int guard_decode(const char *text, struct guard_path *out, int *last_escaped);

// The length of a name of length bytes without the dots and spaces it ends in: the bare form the guard also judges a
// memory card's names in (guard_forms), so a protected name with them after it is the protected one. All of it for a
// name of nothing but dots and spaces.
size_t guard_bare_length(const char *name, size_t length);

// The most forms guard_forms makes.
#define GUARD_FORMS 3

// The forms the guard judges an existing path in, from its text with each name's bytes as they are (any byte but NUL
// and '/', no escapes). A path guard_parse takes is its only form. Otherwise: its bytes, when they fit a guard_path;
// each byte a name can't have (guard_char_ok) as '_', a name over 64 bytes cut to its last 64, and a name ending in '.'
// or a space ending in '_' instead; and on the USB stick also each such character (a UTF-8 sequence, or a byte that
// isn't one) as a '?' that stands for any one character (wild), as the stick's driver folds case and some characters,
// the names cut so too; and on a memory card, when a name ends in '.' or a space, also its bytes with each name's dots and
// spaces at its end left off (but a name of nothing else), so that a protected name with them after it is judged as the
// protected one. A partition is judged without the spaces before it, as the disk's driver reads it. The number of
// forms, or -EINVAL for a text that names no device or partition, -ENAMETOOLONG when a cut form is still longer than
// GUARD_PATH_MAX.
int guard_forms(const char *text, struct guard_path forms[GUARD_FORMS]);

// Whether path is the place rule names, in any case, or with suffix (when not NULL) after its name, as a .part or a
// .bak beside it. In a wild form (guard_forms) a '?' of path stands for any one character.
int guard_same_place(const struct guard_path *rule, const struct guard_path *path, const char *suffix);

// The class of op on path, with a short plain-English reason for Confirm and Never (empty for Free).
// Reading is always Free. Every partition of the hard disk may be changed file by file but the Never ones (__mbr, every
// name starting with __ but __common, and PP.*), and on an APA-Jail disk only OPL's partition (and the launcher
// configs); any change on a memory card that is otherwise Free is Confirm ("Loadout asks before it changes a memory
// card."), and so is one in a partition but OPL's while OPL's partition isn't known (opl_unknown).
enum guard_class guard_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                char *reason, size_t reason_size);

// guard_classify without the memory card's question and the unknown OPL partition's: the class of the place itself. A
// folder walk judges each place inside a folder with this (the folder's own change already asked the question), and a
// file deleted is kept as its .bak only when this says Confirm.
enum guard_class guard_classify_place(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                      char *reason, size_t reason_size);

// The class of a change of path known to be a file, beyond guard_classify's: Never for a file at the root of a memory
// card that holds a FreeMcBoot multi-install, which is FreeMcBoot's there, as its folders are. guard_classify can't
// tell such a file from a save's folder by its path, so it judges a place at that root as a folder, which may be
// deleted or get its times set, but for a rename (a card renames files only); a command that finds a file there asks
// this too. Else Free, with an empty reason.
enum guard_class guard_root_file(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                 size_t reason_size);

// What a partition is, by its type on the disk (parts.h): one for files (PFS), a game (HDLoader's), or any other.
enum guard_part
{
    GUARD_PART_FILES,
    GUARD_PART_GAME,
    GUARD_PART_OTHER
};

// The reason of every change of the hard disk's partitions that a yes allows.
#define GUARD_PARTITIONS_REASON "Loadout asks before it changes the hard disk's partitions."
// Said before it for a partition that a start-up menu starts Loadout Bay from: with it goes that way to it.
#define GUARD_MENU_BAY_REASON "The PS2's start-up menu starts Loadout Bay from this partition."
_Static_assert(sizeof(GUARD_MENU_BAY_REASON " " GUARD_PARTITIONS_REASON) <= GUARD_REASON_MAX, "Both fit in a reason.");
// The reason of every refusal to make or remove a partition on an APA-Jail disk.
#define GUARD_JAIL_PARTITIONS_REASON                                                                                   \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it."
// The reason of every refusal of a change of files on an APA-Jail disk but in OPL's partition.
#define GUARD_APA_JAIL_REASON                                                                                          \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition."

// The class of removing the partition name, a main one of the disk's list as it is there, with its reason: Never, or
// Confirm for every other one. Never, the first that holds: any at all while a launcher's settings couldn't be read whole
// (config_unparsed: a driver or another settings file may be named in what wasn't read), OPL's partition isn't known, or
// Loadout Bay's own isn't (bay_unknown); any on an APA-Jail disk; one without a name; a name the disk's driver would read as another
// (guard_partition_exact); a game; OPL's partition, whatever its name; __common; the other Never partitions (guard_classify);
// and one that holds a driver a launcher loads, a launcher's settings file, or the file Loadout Bay was started from; while
// where that was isn't known at all (bay_unsure), also one that holds any file a launcher starts. Names match in any case, the
// stricter way. Otherwise a partition that holds only files a launcher starts may go: Loadout's question names them.
enum guard_class guard_classify_partition(const struct guard_setup *setup, const char *name, enum guard_part kind,
                                          char *reason, size_t reason_size);

// Whether a new partition may have this name: 1 to 32 letters, digits, '+', '_', '.' and '-', not starting with "__" or
// "PP." in any case (the PS2's own and HDD-OSD's), not ending in a '.', and not the disk speed test's own in any case
// (disk.h's DISK_TEST_PARTITION), which a test removes without asking. Each such name is one guard_partition_exact
// takes. NULL is none.
int guard_partition_name(const char *name);

// The same Never and Confirm rules for a write, without those of the PATH commands alone (an APA-Jail disk's other
// partitions, Loadout Bay's own folder and file, OPL's partition unknown): where Loadout Bay may save its own update,
// which may be a USB stick.
enum guard_class guard_classify_boot(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                     size_t reason_size);

// Whether every change to path is Never by the device rules that hold whatever else is found: the disk's partitions of
// the system and other systems (every name starting with __ but __common) and games' (PP.*), a memory card's boot
// folders and FreeMcBoot's, OSDMenu's and PS2BBL's files, the USB stick's start files. A '?' in path (from
// guard_from_launcher) matches only where a rule takes any character there, so the answer holds for whatever a launcher
// puts in its place: a partition __comm?n may be __common.
int guard_never_place(const struct guard_path *path);

// A path as a launcher config writes it: hdd0:<partition>:pfs:/x, mc?:/x (*both_cards = 1, out is mc0),
// mc0:/x, mc1:/x, the USB stick's mass:/x, mass0:/x and OSDMenu's usb:/x, usb0:/x, usb?:/x and mass?:/x (out is
// mass0), also behind $RUNKELF:. A '?' a launcher fills in (FreeMcBoot's B?DATA-SYSTEM) sets *wild and stays in
// out, which is then only for guard_never_place. A name on a memory card may end in '.' or a space, as the card's driver
// keeps them (not a name of nothing but those); the stick and the disk drop them. A partition is read without the spaces
// before it, as the disk's driver reads it when the launcher mounts it. 0; -ENOENT for a value the launchers
// run as a command, no file ($CDVD, $CDVD_NO_PS2LOGO, $CREDITS, $OSDSYS, $HDDCHECKER, $HOSDSYS, $PSBBN, $XOSD,
// $OSDMENU, $!..., rom0:, cdrom, dvd, OSDSYS, POWEROFF, FASTBOOT, OSDMENU); -EINVAL for anything else, usb1: to usb9:
// and mass1: to mass9: too.
int guard_from_launcher(const char *value, struct guard_path *out, int *both_cards, int *wild);

// guard_from_launcher for a value whose USB stick path has its names in UTF-8, as launchers_parse makes of one a launcher's
// settings give in code page 869 (config_cp869_utf8), the launchers' stick driver's: there a name may also hold letters
// outside ASCII, each a UTF-8 sequence, and its bytes count against a name's 64. Any other device's names are as
// guard_from_launcher takes them.
int guard_from_launcher_utf8(const char *value, struct guard_path *out, int *both_cards, int *wild);

#endif
