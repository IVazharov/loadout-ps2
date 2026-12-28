// Partition lookups and reads have no POSIX form, so this file calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "games.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

#define NAME_MAX_LENGTH (PARTS_NAME_BYTES - 1)

int games_page(struct parts_list *list, games_header header, void *context, u32 first, u32 max, u8 *out, u32 *total,
               u32 *count)
{
    *total = 0;
    *count = 0;
    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        if (!parts_is_game(&entry) || entry.name[0] == '\0')
        {
            continue;
        }

        if (*total >= first && *count < max)
        {
            u8 *slot = out + *count * GAMES_ENTRY_BYTES;
            memset(slot, 0, GAMES_ENTRY_BYTES);
            memcpy(slot, entry.name, strnlen(entry.name, NAME_MAX_LENGTH));
            if (!guard_partition_exact(entry.name) || header(context, entry.name, slot + GAMES_NAME_BYTES) < 0)
            {
                // The game is still listed, so the PC can show it as unreadable.
                memset(slot + GAMES_NAME_BYTES, 0, GAMES_HEADER_BYTES);
                slot[GAMES_ENTRY_FLAGS] = GAMES_FLAG_UNREADABLE;
            }

            (*count)++;
        }

        (*total)++;
    }

    // An error in the middle of the list is never its end.
    return status;
}

int games_find_name(struct parts_list *list, const char *name)
{
    if (!guard_partition_exact(name))
    {
        return -EINVAL;
    }

    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        if (parts_is_game(&entry) && strcmp(entry.name, name) == 0)
        {
            return 0;
        }
    }

    return status < 0 ? status : -ENOENT;
}

// Whether entry is a game partition of the disc ID: HDLGameInstaller names every one PP.<disc ID>.HDL.<title>.
static int is_of_disc(const struct parts_entry *entry, const char *disc_id)
{
    char prefix[48];
    int length = snprintf(prefix, sizeof(prefix), "PP.%s.", disc_id);
    return parts_is_game(entry) && strncmp(entry->name, prefix, (size_t)length) == 0;
}

int games_check_list(struct parts_list *list, const char *name, const char *disc_id)
{
    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        if (!entry.sub && (strcmp(entry.name, name) == 0 || is_of_disc(&entry, disc_id)))
        {
            return -EEXIST;
        }
    }

    return status;
}

int games_of_disc(struct parts_list *list, const char *disc_id, char names[][PARTS_NAME_BYTES], int max)
{
    int count = 0;
    struct parts_entry entry;
    int status = 0;
    while (count < max && (status = parts_next(list, &entry)) > 0)
    {
        // One whose name another partition would open for stays, and the check after this finds its disc ID.
        if (is_of_disc(&entry, disc_id) && guard_partition_exact(entry.name))
        {
            memcpy(names[count++], entry.name, sizeof(entry.name));
        }
    }

    return status < 0 ? status : count;
}

#ifdef _EE

#include <io_common.h>
#include <unistd.h>

#include <fileXio_rpc.h>

// The HDLoader header sits 1 MB + 4 KB into the main partition. Reads on an
// open partition already start 4 KB in, after the APA header.
#define HEADER_OFFSET 0x100000

static u8 header[GAMES_HEADER_BYTES] __attribute__((aligned(64)));

static int read_entry(const char *name, u8 *out)
{
    memset(out, 0, GAMES_ENTRY_BYTES);
    memcpy(out, name, strnlen(name, NAME_MAX_LENGTH));

    char path[48];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    // fileXio takes iomanX flags, not newlib ones: newlib's O_RDONLY is 0,
    // which opens the partition for neither reading nor writing.
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return fd;
    }

    int result = fileXioLseek(fd, HEADER_OFFSET, SEEK_SET);
    if (result >= 0)
    {
        result = fileXioRead(fd, header, sizeof(header));
    }

    fileXioClose(fd);
    if (result < 0)
    {
        return result;
    }

    if (result != GAMES_HEADER_BYTES)
    {
        return -EIO;
    }

    memcpy(out + GAMES_NAME_BYTES, header, GAMES_HEADER_BYTES);
    return 0;
}

// A game's header (games_header), by read_entry.
static int list_header(void *context, const char *name, u8 *out)
{
    (void)context;
    static u8 entry[GAMES_ENTRY_BYTES];
    int status = read_entry(name, entry);
    if (status == 0)
    {
        memcpy(out, entry + GAMES_NAME_BYTES, GAMES_HEADER_BYTES);
    }

    return status;
}

int games_list(u32 first, u32 max, u8 *out, u32 *total, u32 *count)
{
    *total = 0;
    *count = 0;
    struct parts_list list;
    int status = parts_open(&list);
    if (status == 0)
    {
        status = games_page(&list, list_header, NULL, first, max, out, total, count);
        parts_close(&list);
    }

    return status;
}

int games_there(const char *name)
{
    struct parts_list list;
    int status = parts_open(&list);
    if (status == 0)
    {
        status = games_find_name(&list, name);
        parts_close(&list);
    }

    return status;
}

int games_read(const char *name, u8 *out)
{
    int status = games_there(name);
    return status < 0 ? status : read_entry(name, out);
}

int games_check_new(const char *name, const char *disc_id)
{
    struct parts_list list;
    int status = parts_open(&list);
    if (status == 0)
    {
        status = games_check_list(&list, name, disc_id);
        parts_close(&list);
    }

    return status;
}

int games_find(const char *disc_id, char names[][PARTS_NAME_BYTES], int max)
{
    struct parts_list list;
    int status = parts_open(&list);
    if (status == 0)
    {
        status = games_of_disc(&list, disc_id, names, max);
        parts_close(&list);
    }

    return status;
}

#endif
