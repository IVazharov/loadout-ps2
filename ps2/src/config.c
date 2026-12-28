#include "config.h"

#include <ctype.h>
#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#define MAX_FILE_BYTES 2048

// Parses "a.b.c.d" into an lwIP address.
static int parse_address(const char *text, struct ip4_addr *address)
{
    unsigned int a, b, c, d;
    char extra;
    if (sscanf(text, "%u.%u.%u.%u%c", &a, &b, &c, &d, &extra) != 4 || a > 255 || b > 255 || c > 255 || d > 255)
    {
        return 0;
    }

    IP4_ADDR(address, a, b, c, d);
    return 1;
}

static int parse_switch(const char *text, int *value)
{
    if (strcasecmp(text, "on") == 0 || strcasecmp(text, "yes") == 0 || strcmp(text, "1") == 0)
    {
        *value = 1;
        return 1;
    }

    if (strcasecmp(text, "off") == 0 || strcasecmp(text, "no") == 0 || strcmp(text, "0") == 0)
    {
        *value = 0;
        return 1;
    }

    return 0;
}

static char *trim(char *text)
{
    while (isspace((unsigned char)*text))
    {
        text++;
    }

    char *end = text + strlen(text);
    while (end > text && isspace((unsigned char)end[-1]))
    {
        *--end = '\0';
    }

    return text;
}

void config_path_beside(const char *elf_path, char *path, size_t size)
{
    const char *slash = strrchr(elf_path, '/');
    const char *colon = strchr(elf_path, ':');
    const char *end = slash != NULL ? slash + 1 : colon != NULL ? colon + 1 : elf_path;
    snprintf(path, size, "%.*s%s", (int)(end - elf_path), elf_path, CONFIG_FILE_NAME);
}

// The length of the mount point at the start of text: "pfs" and any digits after it, or 0 without one.
static size_t mount_point_length(const char *text, size_t size)
{
    if (size < 3 || strncmp(text, "pfs", 3) != 0)
    {
        return 0;
    }

    size_t length = 3;
    while (length < size && isdigit((unsigned char)text[length]))
    {
        length++;
    }

    return length;
}

int config_split_hdd_path(const char *elf_path, char *partition, size_t partition_size, char *inner, size_t inner_size)
{
    if (strncmp(elf_path, "hdd0:", 5) != 0)
    {
        return 0;
    }

    // A partition name with anything but these could start an hdd0: password.
    const char *name = elf_path + 5;
    size_t field = strspn(name, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+_.-");
    if (field == 0 || name[field] != ':')
    {
        return 0;
    }

    // Then the mount point the path was written for: "pfs0:" from OPL, "pfs:" in the ps2sdk form.
    size_t length = field;
    const char *rest = name + field + 1;
    size_t mount = mount_point_length(rest, strlen(rest));
    if (mount > 0 && rest[mount] == ':')
    {
        rest += mount + 1;
    }
    else
    {
        // ps2sdk's loader puts the partition and the path it was given together with nothing between, so
        // wLaunchELF, which gives it "hdd0:__common" and "pfs0:/loadout-bay.elf", starts the ELF as
        // "hdd0:__commonpfs0:/loadout-bay.elf". The mount point then ends the partition's field.
        size_t digits = 0;
        while (digits < field && isdigit((unsigned char)name[field - 1 - digits]))
        {
            digits++;
        }

        if (field < digits + 4 || mount_point_length(name + field - digits - 3, digits + 3) != digits + 3)
        {
            return 0;
        }

        length = field - digits - 3;
    }

    rest += strspn(rest, "/");
    if (length >= partition_size || *rest == '\0' || strlen(rest) >= inner_size)
    {
        return 0;
    }

    memcpy(partition, name, length);
    partition[length] = '\0';
    strcpy(inner, rest);
    return 1;
}

int config_wire_path(const char *elf_path, char *wire, size_t size)
{
    char partition[40];
    char inner[256];
    int written;
    if (elf_path == NULL)
    {
        return 0;
    }

    if (config_split_hdd_path(elf_path, partition, sizeof(partition), inner, sizeof(inner)))
    {
        written = snprintf(wire, size, "hdd0:%s/%s", partition, inner);
    }
    else if (strncasecmp(elf_path, "mass:", 5) == 0 || strncasecmp(elf_path, "mass0:", 6) == 0)
    {
        const char *rest = strchr(elf_path, ':') + 1;
        written = snprintf(wire, size, "mass0:/%s", rest + strspn(rest, "/"));
    }
    else if (strncasecmp(elf_path, "mc0:", 4) == 0 || strncasecmp(elf_path, "mc1:", 4) == 0)
    {
        const char *rest = elf_path + 4;
        written = snprintf(wire, size, "mc%c:/%s", elf_path[2], rest + strspn(rest, "/"));
    }
    else
    {
        return 0;
    }

    return written >= 0 && (size_t)written < size;
}

// OPL's own sizes (its include/config.h and hddsupport.c): a key's 32 bytes, a value's 256, and the 64 bytes
// hddFindOPLPartition copies the partition's name into.
#define OPL_KEY_BYTES 32
#define OPL_VALUE_BYTES 256
#define OPL_NAME_BYTES 64
// The longest partition name the disk's driver takes (hdd_fio.c, APA_IDMAX).
#define OPL_PARTITION_MAX 32

int config_opl_partition(const char *text, size_t length, char *name, size_t size)
{
    char prefix[OPL_KEY_BYTES] = "";
    char value[OPL_VALUE_BYTES] = "";
    int found = 0;
    size_t at = 0;

    // OPL's line reader stops at a NUL byte as at the file's end.
    if (memchr(text, '\0', length) != NULL)
    {
        return -EILSEQ;
    }

    if (length >= 3 && memcmp(text, "\xEF\xBB\xBF", 3) == 0)
    {
        at = 3;
    }

    while (at < length)
    {
        const char *line = text + at;
        const char *end = memchr(line, '\n', length - at);
        size_t n = end != NULL ? (size_t)(end - line) : length - at;
        at += n + (end != NULL ? 1 : 0);
        if (n > 0 && line[n - 1] == '\r')
        {
            n--;
        }

        // readFileBuffer skips a comment line whole.
        if (n > 0 && line[0] == '#')
        {
            continue;
        }

        // splitAssignment: the spaces and tabs first skipped, the key before the first '=', the value after it.
        size_t skip = 0;
        while (skip < n && (line[skip] == ' ' || line[skip] == '\t'))
        {
            skip++;
        }

        const char *equals = memchr(line + skip, '=', n - skip);
        if (equals == NULL)
        {
            // parsePrefix: "x:" with a ':' after the line's first byte; any other line leaves the prefix as it is.
            const char *colon = memchr(line, ':', n);
            if (colon != NULL && colon != line)
            {
                size_t prefix_length = (size_t)(colon - line);
                if (prefix_length >= sizeof(prefix))
                {
                    return -EILSEQ; // OPL copies it into 32 bytes all the same
                }

                memcpy(prefix, line, prefix_length);
                prefix[prefix_length] = '\0';
            }

            continue;
        }

        // A line with a key that doesn't start with a space or a tab ends the prefix.
        if (line[0] != ' ' && line[0] != '\t')
        {
            prefix[0] = '\0';
        }

        // A key of 32 bytes or more is cut to 31 by OPL, never hdd_partition's 13.
        size_t key_length = (size_t)(equals - (line + skip));
        if (key_length >= OPL_KEY_BYTES)
        {
            continue;
        }

        char key[OPL_KEY_BYTES];
        char composed[OPL_KEY_BYTES];
        memcpy(key, line + skip, key_length);
        key[key_length] = '\0';
        // OPL's composedKey: "<prefix>_<key>", cut to 31 bytes as it is.
        int written = snprintf(composed, sizeof(composed), "%s%s%s", prefix, prefix[0] != '\0' ? "_" : "", key);
        if (written > 0 && strcmp(composed, "hdd_partition") == 0)
        {
            size_t value_length = n - (size_t)(equals + 1 - line);
            value_length = value_length < sizeof(value) - 1 ? value_length : sizeof(value) - 1;
            memcpy(value, equals + 1, value_length);
            value[value_length] = '\0';
            found = 1;
        }
    }

    if (!found)
    {
        return -ENOENT;
    }

    // configGetStrCopy into hddFindOPLPartition's 64 bytes.
    value[OPL_NAME_BYTES - 1] = '\0';
    size_t name_length = strlen(value);
    if (name_length == 0 || name_length > OPL_PARTITION_MAX || name_length >= size)
    {
        return -ENOTDIR;
    }

    for (size_t i = 0; i < name_length; i++)
    {
        char c = value[i];
        if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '+' || c == '_'
              || c == '.' || c == '-'))
        {
            return -ENOTDIR;
        }
    }

    memcpy(name, value, name_length + 1);
    return 0;
}

// Code page 869's bytes from 0x80 as Unicode, as FatFs's table (third_party/ps2sdk-bdmfs-fatfs/src/fatfs/ffunicode.c,
// uc869) has them, 0xC6's 0x0A30 too: ps2sdk's own driver gave names in the code page by it, and the stick's driver now
// gives a short name's bytes in UTF-8 by it.
static const unsigned short cp869[128] = {
    0x00B7, 0x00B7, 0x00B7, 0x00B7, 0x00B7, 0x00B7, 0x0386, 0x00B7, 0x00B7, 0x00AC, 0x00A6, 0x2018, 0x2019, 0x0388, 0x2015, 0x0389,
    0x038A, 0x03AA, 0x038C, 0x00B7, 0x00B7, 0x038E, 0x03AB, 0x00A9, 0x038F, 0x00B2, 0x00B3, 0x03AC, 0x00A3, 0x03AD, 0x03AE, 0x03AF,
    0x03CA, 0x0390, 0x03CC, 0x03CD, 0x0391, 0x0392, 0x0393, 0x0394, 0x0395, 0x0396, 0x0397, 0x00BD, 0x0398, 0x0399, 0x00AB, 0x00BB,
    0x2591, 0x2592, 0x2593, 0x2502, 0x2524, 0x039A, 0x039B, 0x039C, 0x039D, 0x2563, 0x2551, 0x2557, 0x255D, 0x039E, 0x039F, 0x2510,
    0x2514, 0x2534, 0x252C, 0x251C, 0x2500, 0x253C, 0x0A30, 0x03A1, 0x255A, 0x2554, 0x2569, 0x2566, 0x2560, 0x2550, 0x256C, 0x03A3,
    0x03A4, 0x03A5, 0x03A6, 0x03A7, 0x03A8, 0x03A9, 0x03B1, 0x03B2, 0x03B3, 0x2518, 0x250C, 0x2588, 0x2584, 0x03B4, 0x03B5, 0x2580,
    0x03B6, 0x03B7, 0x03B8, 0x03B9, 0x03BA, 0x03BB, 0x03BC, 0x03BD, 0x03BE, 0x03BF, 0x03C0, 0x03C1, 0x03C3, 0x03C2, 0x03C4, 0x0384,
    0x00AD, 0x00B1, 0x03C5, 0x03C6, 0x03C7, 0x00A7, 0x03C8, 0x0385, 0x00B0, 0x00A8, 0x03C9, 0x03CB, 0x03B0, 0x03CE, 0x25A0, 0x00A0};

int config_cp869_utf8(const char *text, char *out, size_t size)
{
    int converted = 0;
    size_t used = 0;
    for (const unsigned char *c = (const unsigned char *)text; *c != '\0'; c++)
    {
        unsigned code = *c < 0x80 ? *c : cp869[*c - 0x80];
        size_t bytes = code < 0x80 ? 1 : code < 0x800 ? 2 : 3;
        if (used + bytes >= size)
        {
            return -ENAMETOOLONG;
        }

        if (bytes == 1)
        {
            out[used++] = (char)code;
            continue;
        }

        converted = 1;
        if (bytes == 3)
        {
            out[used++] = (char)(0xE0 | code >> 12);
        }

        out[used++] = (char)((bytes == 2 ? 0xC0 : 0x80) | (code >> 6 & 0x3F));
        out[used++] = (char)(0x80 | (code & 0x3F));
    }

    out[used] = '\0';
    return converted;
}

int config_stick_utf8(const char *elf_path, char *out, size_t size)
{
    if (strncasecmp(elf_path, "mass:", 5) != 0 && strncasecmp(elf_path, "mass0:", 6) != 0)
    {
        return 0;
    }

    return config_cp869_utf8(elf_path, out, size);
}

int config_utf8_ok(const char *text)
{
    const unsigned char *c = (const unsigned char *)text;
    while (*c != 0)
    {
        unsigned lead = *c++;
        int more = lead < 0x80 ? 0 : lead >= 0xC2 && lead <= 0xDF ? 1 : lead >= 0xE0 && lead <= 0xEF ? 2
                                 : lead >= 0xF0 && lead <= 0xF4 ? 3 : -1;
        if (more < 0)
        {
            return 0;
        }

        static const unsigned least[] = {0, 0x80, 0x800, 0x10000};
        unsigned code = lead & (0x7Fu >> more);
        for (int i = 0; i < more; i++, c++)
        {
            if ((*c & 0xC0) != 0x80)
            {
                return 0;
            }

            code = code << 6 | (*c & 0x3Fu);
        }

        if (code < least[more] || (code >= 0xD800 && code <= 0xDFFF) || code > 0x10FFFF)
        {
            return 0;
        }
    }

    return 1;
}

enum config_result config_load(const char *path, struct net_config *config, char *error, size_t error_size)
{
    static char text[MAX_FILE_BYTES + 1];
    FILE *file = fopen(path, "r");
    if (file == NULL)
    {
        return CONFIG_MISSING;
    }

    size_t length = fread(text, 1, MAX_FILE_BYTES, file);
    fclose(file);
    text[length] = '\0';

    int use_dhcp = 0;
    int have_ip = 0, have_netmask = 0, have_gateway = 0;
    struct net_config parsed;
    memset(&parsed, 0, sizeof(parsed));

    // The first mistake makes the file invalid and is the one told. The lines after it are read on for exit= alone, which
    // holds whatever is wrong with the network settings, and which the settings screen writes again (main.c).
    int mistakes = 0;
    int line_number = 0;
    for (char *line = strtok(text, "\r\n"); line != NULL; line = strtok(NULL, "\r\n"))
    {
        line_number++;
        line = trim(line);
        if (*line == '\0' || *line == '#')
        {
            continue;
        }

        char *equals = strchr(line, '=');
        if (equals == NULL)
        {
            if (mistakes++ == 0)
            {
                snprintf(error, error_size, "Line %d has no '='.", line_number);
            }

            continue;
        }

        *equals = '\0';
        char *key = trim(line);
        char *value = trim(equals + 1);
        int ok;
        if (strcasecmp(key, "dhcp") == 0)
        {
            ok = parse_switch(value, &use_dhcp);
        }
        else if (strcasecmp(key, "ip") == 0)
        {
            ok = have_ip = parse_address(value, &parsed.ip);
        }
        else if (strcasecmp(key, "netmask") == 0)
        {
            ok = have_netmask = parse_address(value, &parsed.netmask);
        }
        else if (strcasecmp(key, "gateway") == 0)
        {
            ok = have_gateway = parse_address(value, &parsed.gateway);
        }
        else if (strcasecmp(key, "exit") == 0)
        {
            // Empty means the PS2's menu; anything else names a device.
            ok = strlen(value) < sizeof(parsed.exit_elf) && (*value == '\0' || strchr(value, ':') != NULL);
            if (ok)
            {
                strcpy(parsed.exit_elf, value);
            }
        }
        else
        {
            if (mistakes++ == 0)
            {
                snprintf(error, error_size, "Line %d has an unknown setting: '%.16s'.", line_number, key);
            }

            continue;
        }

        if (!ok && mistakes++ == 0)
        {
            snprintf(error, error_size, "Line %d has a wrong value: '%.16s'.", line_number, value);
        }
    }

    if (mistakes > 0)
    {
        strcpy(config->exit_elf, parsed.exit_elf);
        return CONFIG_INVALID;
    }

    if (!use_dhcp && !(have_ip && have_netmask && have_gateway))
    {
        snprintf(error, error_size, "It needs ip, netmask and gateway, or dhcp=on.");
        strcpy(config->exit_elf, parsed.exit_elf);
        return CONFIG_INVALID;
    }

    parsed.use_dhcp = use_dhcp;
    *config = parsed;
    return CONFIG_LOADED;
}
