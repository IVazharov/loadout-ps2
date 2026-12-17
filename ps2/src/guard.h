// The never-brick guard's path model and classes. Pure C, tested on the PC (`make -C ps2 test`).
//
// Every path a command names is parsed into a guard_path and sorted into Free, Confirm or Never
// before anything touches the disk. The rules are over places (which boot chain uses them), not a
// list of products, so a console hacked in a way we don't know is still protected where it counts.

#ifndef GUARD_H
#define GUARD_H

#include <stddef.h>

#define GUARD_PATH_MAX 255   // the whole path text, as the spec says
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

// What the setup detection found on the console. confirm and never come from the launcher config
// parser; configs are the launcher config files found (writable as Confirm).
struct guard_setup
{
    char opl_partition[33];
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
// space, which FatFs would drop, too long).
int guard_parse(const char *text, struct guard_path *out);

// Back to wire form, device in its canonical case. 0, or -ENOSPC when size is too small.
int guard_format(const struct guard_path *path, char *text, size_t size);

// Whether c may be in a segment: letters, digits, space and _ . - + ( ).
int guard_char_ok(char c);

// Whether name is one segment as guard_parse takes it: 1 to 64 such characters, not "." or "..", not ending in
// '.' or a space.
int guard_name_ok(const char *name);

// The wire form of an existing name (docs/bay-protocol.md, "Paths and the guard"): guard_parse's form, where a segment
// may also carry any byte as %XX (two hex digits, in either case). out holds the bytes. A segment decodes to 1 to 255
// bytes (the partition to 1 to 32, with no ',', which the disk's driver reads as its password's start), with no NUL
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
// protected one. The number of forms, or -EINVAL for a text that names no device or partition, -ENAMETOOLONG
// when a cut form is still longer than GUARD_PATH_MAX.
int guard_forms(const char *text, struct guard_path forms[GUARD_FORMS]);

// Whether path is the place rule names, in any case, or with suffix (when not NULL) after its name, as a .part or a
// .bak beside it. In a wild form (guard_forms) a '?' of path stands for any one character.
int guard_same_place(const struct guard_path *rule, const struct guard_path *path, const char *suffix);

// The class of op on path, with a short plain-English reason for Confirm and Never (empty for Free).
// Reading is always Free. Of the hard disk only OPL's partition (and the launcher configs) may be changed; any
// change on a memory card that is otherwise Free is Confirm ("Loadout asks before it changes a memory card.").
enum guard_class guard_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                char *reason, size_t reason_size);

// guard_classify without the memory-card question: the class of the place itself. A folder walk judges each
// place inside a folder with this (the folder's own change already asked the card's question), and a file
// deleted is kept as its .bak only when this says Confirm.
enum guard_class guard_classify_place(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                      char *reason, size_t reason_size);

// The class of a change of path known to be a file, beyond guard_classify's: Never for a file at the root of a memory
// card that holds a FreeMcBoot multi-install, which is FreeMcBoot's there, as its folders are. guard_classify can't
// tell such a file from a save's folder by its path, so it judges a place at that root as a folder, which may be
// deleted or get its times set, but for a rename (a card renames files only); a command that finds a file there asks
// this too. Else Free, with an empty reason.
enum guard_class guard_root_file(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                 size_t reason_size);

// The same Never and Confirm rules for a write, without the scope rule and without the protection
// of Loadout Bay's own folder: where Loadout Bay may save its own update, which may be a USB stick.
enum guard_class guard_classify_boot(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                     size_t reason_size);

// Whether every change to path is Never by the device rules that hold whatever else is found: the disk's system and
// game partitions, a memory card's boot folders and FreeMcBoot's, OSDMenu's and PS2BBL's files, the USB stick's start
// files. A '?' in path (from guard_from_launcher) matches only where a rule takes any character there, so the answer
// holds for whatever a launcher puts in its place.
int guard_never_place(const struct guard_path *path);

// A path as a launcher config writes it: hdd0:<partition>:pfs:/x, mc?:/x (*both_cards = 1, out is mc0),
// mc0:/x, mc1:/x, the USB stick's mass:/x, mass0:/x and OSDMenu's usb:/x, usb0:/x, usb?:/x and mass?:/x (out is
// mass0), also behind $RUNKELF:. A '?' a launcher fills in (FreeMcBoot's B?DATA-SYSTEM) sets *wild and stays in
// out, which is then only for guard_never_place. A name on a memory card may end in '.' or a space, as the card's driver
// keeps them (not a name of nothing but those); the stick and the disk drop them. 0; -ENOENT for a value the launchers
// run as a command, no file ($CDVD, $CDVD_NO_PS2LOGO, $CREDITS, $OSDSYS, $HDDCHECKER, $HOSDSYS, $PSBBN, $XOSD,
// $OSDMENU, $!..., rom0:, cdrom, dvd, OSDSYS, POWEROFF, FASTBOOT, OSDMENU); -EINVAL for anything else, usb1: to usb9:
// and mass1: to mass9: too.
int guard_from_launcher(const char *value, struct guard_path *out, int *both_cards, int *wild);

#endif
