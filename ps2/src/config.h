// Loadout Bay network settings from loadout-bay.cfg.
//
// The file sits next to the ELF and holds key=value lines:
//
//   dhcp=off
//   ip=192.168.1.50
//   netmask=255.255.255.0
//   gateway=192.168.1.1
//   exit=mc0:/APPS/OPNPS2LD.ELF
//
// A missing file means DHCP. With dhcp=on the addresses are ignored. Without a
// dhcp line, the file means a static address. Blank lines and lines starting
// with # are skipped. exit names an ELF that Exit starts instead of returning
// to the PS2's menu, in the forms of argv[0] (an OPL app on the hard disk is
// "hdd0:+OPL:pfs:/APPS/...").

#ifndef LOADOUT_CONFIG_H
#define LOADOUT_CONFIG_H

#include <ps2ip.h>
#include <stddef.h>

#define CONFIG_FILE_NAME "loadout-bay.cfg"
#define CONFIG_PATH_LENGTH 128
// Room for the file the TV's settings screen writes, and more.
#define CONFIG_SAVED_BYTES (64 + CONFIG_PATH_LENGTH * 2)

enum config_result
{
    CONFIG_LOADED,
    CONFIG_MISSING,
    CONFIG_INVALID,
};

struct net_config
{
    int use_dhcp;
    struct ip4_addr ip;
    struct ip4_addr netmask;
    struct ip4_addr gateway;
    // Empty for the PS2's menu.
    char exit_elf[CONFIG_PATH_LENGTH];
};

// Writes the path of loadout-bay.cfg in the folder of elf_path, for example
// "mass:/APPS/loadout-bay.elf" gives "mass:/APPS/loadout-bay.cfg".
void config_path_beside(const char *elf_path, char *path, size_t size);

// An ELF that OPL starts from the hard disk gets a path such as
// "hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf": the partition, then the
// path on it while it was mounted. Splits that into "+OPL" and
// "APPS/Loadout-Bay/loadout-bay.elf" and returns 1; returns 0 for any other path.
// Also takes ps2sdk's "hdd0:+OPL:pfs:/APPS/..." and the form wLaunchELF's
// starts get, with no colon after the partition: "hdd0:__commonpfs0:/loadout-bay.elf".
int config_split_hdd_path(const char *elf_path, char *partition, size_t partition_size, char *inner, size_t inner_size);

// An ELF's start path in the wire form of the PATH commands (docs/bay-protocol.md): a hard disk path that
// config_split_hdd_path takes as "hdd0:<partition>/<path>", "mass:" and "mass0:" as "mass0:/<path>", "mc0:" and
// "mc1:" as "mc0:/<path>" and "mc1:/<path>" (device in any case). Returns 1, or 0 for any other path (cdrom0:,
// host:, none) or one that doesn't fit in size. Its names aren't checked: guard_parse does that.
int config_wire_path(const char *elf_path, char *wire, size_t size);

// OPL's partition as OPL reads hdd0:__common/OPL/conf_hdd.cfg (its src/config.c, configReadFileBuffer, and src/util.c,
// readFileBuffer), from the text of length bytes: a UTF-8 byte order mark at its start skipped; lines that end at '\n',
// with one '\r' before it, or at the text's end, left off; a line starting with '#' skipped; in any other, the spaces
// and tabs it starts with skipped, the key all before the first '=' and the value all after it, as they are; a line with
// no '=' but a ':' after its first byte makes the bytes before the ':' a prefix, which each following line starting with
// a space or a tab puts before its key with a '_', until a line with a '=' that doesn't start so; keys compared byte for
// byte, the last hdd_partition winning, its value cut to 255 bytes, then to 63 as hddFindOPLPartition takes it. Returns 0
// with the value in name (room for size bytes): 1 to 32 letters, digits, '+', '_', '.' or '-'; -ENOENT when no line
// sets hdd_partition, so OPL uses no partition; -EILSEQ when OPL's own reading isn't sure: a NUL byte (its line reader
// stops there), or a prefix of 32 bytes or more (its copy runs past its 32 bytes); -ENOTDIR for any other value, one
// Loadout Bay puts no files in.
int config_opl_partition(const char *text, size_t length, char *name, size_t size);

// The start path of a Loadout Bay started from the USB stick ("mass:" or "mass0:", in any case) by a launcher whose stick
// driver gives names in code page 869, as ps2sdk's own FAT driver did, in UTF-8, as Loadout Bay's stick driver names them
// (FF_LFN_UNICODE 2): each byte from 0x80 as the table of FatFs, the driver both use, gives it. Returns 1 with the path
// in out (room for size bytes); 0 when there is nothing to convert, off the stick or with no such byte; -ENAMETOOLONG when
// it doesn't fit.
int config_stick_utf8(const char *elf_path, char *out, size_t size);

// text with each byte from 0x80 taken as a letter of code page 869 by FatFs's table, as config_stick_utf8 takes it,
// in UTF-8. 1 with it in out (room for size bytes); 0 when no byte was converted (out holds text); -ENAMETOOLONG when it
// doesn't fit.
int config_cp869_utf8(const char *text, char *out, size_t size);

// Whether text is UTF-8 as RFC 3629 has it: no byte that starts nothing, no sequence cut short, no overlong form, no
// surrogate, nothing past U+10FFFF. The stick's driver gives every name so (FatFs's put_utf).
int config_utf8_ok(const char *text);

// Reads the file at path. On CONFIG_INVALID, error says what is wrong in one line, the first
// mistake, for the TV's network settings: the file's own words come last, as a long one is cut there.
// Of config only exit_elf is set then, when the file has a good exit=.
enum config_result config_load(const char *path, struct net_config *config, char *error, size_t error_size);

#endif
