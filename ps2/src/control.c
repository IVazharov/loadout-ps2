#include "control.h"
#include "bench.h"
#include "browse.h"
#include "disk.h"
#include "files.h"
#include "games.h"
#include "install.h"
#include "opljob.h"
#include "parts.h"
#include "paths.h"
#include "setup.h"
#include "ui.h"
#include "upgrade.h"
#include "wire.h"
#include "work.h"

#include <errno.h>
#include <kernel.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

#define CONTROL_MAGIC 0x3143424Cu  // "LBC1"
#define HEADER_BYTES 12
// A FILE_WRITE carries a 64 KiB chunk after its 76-byte fields, a PATH_WRITE after its 264.
#define MAX_REQUEST_BYTES (FILES_CHUNK_MAX + 512)
_Static_assert(MAX_REQUEST_BYTES >= PATHS_FIELDS_BYTES + 4 + PATHS_CHUNK_MAX, "A PATH_WRITE must fit.");
#define LIST_PAGE_GAMES 64
#define MAX_REPLY_BYTES (8 + LIST_PAGE_GAMES * GAMES_ENTRY_BYTES)
_Static_assert(MAX_REPLY_BYTES >= FILES_CHUNK_MAX && MAX_REPLY_BYTES >= 8 + FILES_LIST_PAGE * FILES_ENTRY_BYTES,
               "A file reply must fit in the reply buffer.");
_Static_assert(MAX_REPLY_BYTES >= PATHS_CHUNK_MAX && MAX_REPLY_BYTES >= 8 + PATHS_LIST_PAGE * PATHS_ENTRY_BYTES
                   && MAX_REPLY_BYTES >= SETUP_INFO_MAX && MAX_REPLY_BYTES >= PATHS_TREE_REPLY_BYTES
                   && MAX_REPLY_BYTES >= PATHS_DELETE_REPLY_BYTES
                   && MAX_REPLY_BYTES >= PATHS_CARD_INFO_BYTES && MAX_REPLY_BYTES >= BROWSE_REPLY_MAX
                   && MAX_REPLY_BYTES >= BROWSE_PLACE_REPLY_BYTES && MAX_REPLY_BYTES >= PARTS_REPLY_MAX,
               "A path reply must fit in the reply buffer.");
#define IDLE_SECONDS 30
// The wait for the next request is made of short ones, so that leaving the PS2 ends it soon.
#define IDLE_STEP_MS 250

#define COMMAND_HELLO 1
#define COMMAND_FREE_SPACE 2
#define COMMAND_LIST_GAMES 3
#define COMMAND_READ_ENTRY 4
#define COMMAND_INSTALL_BEGIN 5
#define COMMAND_INSTALL_STATUS 6
#define COMMAND_INSTALL_END 7
#define COMMAND_REMOVE_INCOMPLETE 8
#define COMMAND_READ_SECTORS 9
#define COMMAND_CHECKSUM_SECTORS 10
#define COMMAND_DELETE_GAME 11
#define COMMAND_UPDATE_GAME 12
#define COMMAND_FILE_LIST 13
#define COMMAND_FILE_READ 14
#define COMMAND_FILE_WRITE 15
#define COMMAND_FILE_COMMIT 16
#define COMMAND_FILE_DELETE 17
#define COMMAND_ELF_BEGIN 18
#define COMMAND_ELF_DATA 19
#define COMMAND_ELF_RUN 20
#define COMMAND_ELF_SAVE 21
#define COMMAND_FILE_RUNS 22
#define COMMAND_FILE_SPACE 23
// New in 0.11.0, without a new protocol version: an older Loadout Bay answers
// them -ENOSYS, and Loadout then ends the install with INSTALL_END.
#define COMMAND_INSTALL_FINISH 24
#define COMMAND_CHECK_STATUS 25
#define COMMAND_CHECK_STOP 26
#define CHECK_STATUS_REPLY_BYTES 40
// New in 0.12.0, still protocol 8: an older Loadout Bay answers them -ENOSYS, which tells Loadout it needs
// a newer one. Every PATH request starts with the flags word and the path field (paths.h).
#define COMMAND_CONSOLE_INFO 27
#define COMMAND_PATH_LIST 28
#define COMMAND_PATH_CLASS 29
#define COMMAND_PATH_READ 30
#define COMMAND_PATH_WRITE 31
#define COMMAND_PATH_COMMIT 32
#define COMMAND_PATH_MKDIR 33
#define COMMAND_PATH_DELETE 34
#define COMMAND_PATH_RENAME 35
// New in 0.12.0-dev.132: what is under a path, counted over several requests.
#define COMMAND_PATH_TREE 36
// New in 0.12.0-dev.134: what is in each memory card slot, and a card's format.
#define COMMAND_CARD_INFO 37
#define COMMAND_CARD_FORMAT 38
// New in 0.12.0-dev.136: a memory card entry's times and permission bits.
#define COMMAND_PATH_SETINFO 39
// New in 0.12.0-dev.257: a folder as the Files tab shows it, with each entry's class, and the classes of a copy's items.
#define COMMAND_PATH_BROWSE 40
#define COMMAND_PATH_CLASSES 41
// New in 0.12.0-dev.265: a place's free room, the USB stick's counted by its driver.
#define COMMAND_PLACE_SPACE 42
// New in 0.12.0-dev.274: the hard disk's partitions, its free room and the sizes that fit.
#define COMMAND_PART_LIST 43
// New in 0.12.0-dev.276: a partition prepared for files made, and one removed.
#define COMMAND_PART_MAKE 44
#define COMMAND_PART_REMOVE 45
// New in 0.12.0-dev.280: the partition list looked at, and one that lost its end, or since dev.283 an entry, repaired.
#define COMMAND_PART_REPAIR 46
// New in 0.12.0-dev.339: OPL's partition made bigger, or OPL switched to another one, how it goes, and its end.
#define COMMAND_OPL_MOVE 47
#define COMMAND_OPL_SWITCH 48
#define COMMAND_OPL_STATUS 49
#define COMMAND_OPL_CANCEL 50

#define HELLO_REPLY_BYTES (24 + UPGRADE_TAG_BYTES)
#define HELLO_FLAG_DISK 0x1u
// A job of opljob.h runs: only HELLO, OPL_STATUS and OPL_CANCEL are answered.
#define HELLO_FLAG_OPL_JOB 0x2u
#define VERSION_BYTES 16
#define FREE_SPACE_REPLY_BYTES 16
#define INSTALL_BEGIN_REQUEST_BYTES 252
#define INSTALL_BEGIN_REPLY_BYTES (GAMES_NAME_BYTES + 4)
#define INSTALL_STATUS_REPLY_BYTES 24
#define UPDATE_GAME_REQUEST_BYTES (GAMES_NAME_BYTES + INSTALL_TITLE_BYTES + 4)
// File commands start with the folder and the name field.
#define FILE_FIELDS_BYTES (4 + FILES_NAME_BYTES)

static int listener = -1;

// How a connection ends as a rule: Loadout closed it, or can't be reached any more.
static const char LEFT[] = STATUS_LEFT_LINE;
// At a 64-byte boundary, so a chunk for a memory card goes to the card's driver in the same pieces in every build
// (PATHS_CARD_FIRST_PIECE).
static u8 request[MAX_REQUEST_BYTES] __attribute__((aligned(64)));
_Static_assert(64 - (PATHS_FIELDS_BYTES + 4) % 64 == PATHS_CARD_FIRST_PIECE, "A PATH_WRITE's first piece on a memory card.");
// The reply header and payload go out in one send, so a small reply does not
// wait for the PC to acknowledge the header first.
static u8 reply[HEADER_BYTES + MAX_REPLY_BYTES];

int control_open(void)
{
    listener = wire_open_socket(SOCK_STREAM, CONTROL_PORT);
    return listener >= 0 ? 0 : -1;
}

int control_add_fd(fd_set *set)
{
    FD_SET(listener, set);
    return listener;
}

static int hello(u32 length, u8 *out, u32 *out_length)
{
    if (length != 4)
    {
        return -EINVAL;
    }

    // The reply goes out even when the versions differ, so the PC can name this version.
    memset(out, 0, HELLO_REPLY_BYTES);
    wire_write_u32(out, CONTROL_PROTOCOL_VERSION);
    wire_write_u32(out + 4, (disk_ready() ? HELLO_FLAG_DISK : 0) | (opljob_running() ? HELLO_FLAG_OPL_JOB : 0));
    snprintf((char *)out + 8, VERSION_BYTES, "%s", LOADOUT_VERSION);
    memcpy(out + 24, upgrade_tag(), UPGRADE_TAG_BYTES);
    *out_length = HELLO_REPLY_BYTES;
    return wire_read_u32(request) == CONTROL_PROTOCOL_VERSION ? 0 : -EPROTONOSUPPORT;
}

static int free_space(u32 length, u8 *out, u32 *out_length)
{
    if (length != 0)
    {
        return -EINVAL;
    }

    // Only the room where new partitions may end counts, as on the screen.
    u64 total, free;
    int cause;
    int status = disk_room(&total, &free, &cause);
    if (status < 0)
    {
        return status;
    }

    wire_write_u64(out, total);
    wire_write_u64(out + 8, free);
    *out_length = FREE_SPACE_REPLY_BYTES;
    return 0;
}

static int list_games(u32 length, u8 *out, u32 *out_length)
{
    if (length != 4)
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u32 total, count;
    int status = games_list(wire_read_u32(request), LIST_PAGE_GAMES, out + 8, &total, &count);
    if (status < 0)
    {
        return status;
    }

    wire_write_u32(out, total);
    wire_write_u32(out + 4, count);
    *out_length = 8 + count * GAMES_ENTRY_BYTES;
    return 0;
}

// A request that is only a partition name: 1 to 32 bytes, without a NUL.
// Copies it into name (33 bytes).
static int request_name(u32 length, char *name)
{
    if (length == 0 || length > 32)
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    memcpy(name, request, length);
    name[length] = '\0';
    return 0;
}

static int read_entry(u32 length, u8 *out, u32 *out_length)
{
    char name[33];
    int status = request_name(length, name);
    if (status == 0)
    {
        status = games_read(name, out);
    }

    if (status < 0)
    {
        return status;
    }

    *out_length = GAMES_ENTRY_BYTES;
    return 0;
}

static int remove_incomplete(u32 length)
{
    char name[33];
    int status = request_name(length, name);
    return status < 0 ? status : install_remove_incomplete(name);
}

static int delete_game(u32 length)
{
    char name[33];
    int status = request_name(length, name);
    return status < 0 ? status : install_delete(name);
}

// Request: the partition name (40 bytes, NUL-padded), the title (160 bytes),
// then the compatibility flags, the transfer type and mode, and the disc type.
// Reply: the game's entry as the disk now holds it.
static int update_game(u32 length, u8 *out, u32 *out_length)
{
    if (length != UPDATE_GAME_REQUEST_BYTES || request[GAMES_NAME_BYTES - 1] != '\0')
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    struct install_edit edit;
    const u8 *fields = request + GAMES_NAME_BYTES + INSTALL_TITLE_BYTES;
    memcpy(edit.title, request + GAMES_NAME_BYTES, INSTALL_TITLE_BYTES);
    edit.compat_flags = fields[0];
    edit.transfer_type = fields[1];
    edit.transfer_mode = fields[2];
    edit.disc_type = fields[3];
    int status = install_update((const char *)request, &edit, out);
    if (status < 0)
    {
        return status;
    }

    *out_length = GAMES_ENTRY_BYTES;
    return 0;
}

// Request: the partition name (40 bytes, NUL-padded), then the part, the first
// sector, and the number of sectors. Reply: the sectors.
static int read_sectors(u32 length, u8 *out, u32 *out_length)
{
    if (length != GAMES_NAME_BYTES + 12 || request[GAMES_NAME_BYTES - 1] != '\0')
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u32 sectors = wire_read_u32(request + GAMES_NAME_BYTES + 8);
    int status = install_read_sectors((const char *)request, wire_read_u32(request + GAMES_NAME_BYTES),
                                      wire_read_u32(request + GAMES_NAME_BYTES + 4), sectors, out);
    if (status < 0)
    {
        return status;
    }

    *out_length = sectors * 512;
    return 0;
}

// Request: the partition name (40 bytes, NUL-padded), then the part, the first
// sector, the number of sectors, and the sectors per read. Reply: the CRC-32C.
static int checksum_sectors(u32 length, u8 *out, u32 *out_length)
{
    if (length != GAMES_NAME_BYTES + 16 || request[GAMES_NAME_BYTES - 1] != '\0')
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u32 crc;
    int status = install_checksum_sectors((const char *)request, wire_read_u32(request + GAMES_NAME_BYTES),
                                          wire_read_u32(request + GAMES_NAME_BYTES + 4),
                                          wire_read_u32(request + GAMES_NAME_BYTES + 8),
                                          wire_read_u32(request + GAMES_NAME_BYTES + 12), &crc);
    if (status < 0)
    {
        return status;
    }

    wire_write_u32(out, crc);
    *out_length = 4;
    return 0;
}

// File requests start with the folder and a NUL-padded name.
static int file_name(u32 length, u32 fields)
{
    if (length < FILE_FIELDS_BYTES + fields || request[FILE_FIELDS_BYTES - 1] != '\0')
    {
        return -EINVAL;
    }

    return disk_ready() ? 0 : -ENODEV;
}

static int file_list(u32 length, u8 *out, u32 *out_length)
{
    if (length != 8)
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u32 total, count;
    int status = files_list(wire_read_u32(request), wire_read_u32(request + 4), out + 8, &total, &count);
    if (status < 0)
    {
        return status;
    }

    wire_write_u32(out, total);
    wire_write_u32(out + 4, count);
    *out_length = 8 + count * FILES_ENTRY_BYTES;
    return 0;
}

// Request: the folder, the name, the offset, and the bytes wanted. Reply: the bytes read.
static int file_read(u32 length, u8 *out, u32 *out_length)
{
    int status = length == FILE_FIELDS_BYTES + 8 ? file_name(length, 8) : -EINVAL;
    if (status == 0)
    {
        status = files_read(wire_read_u32(request), (const char *)request + 4, wire_read_u32(request + FILE_FIELDS_BYTES),
                            wire_read_u32(request + FILE_FIELDS_BYTES + 4), out);
    }

    if (status < 0)
    {
        return status;
    }

    *out_length = (u32)status;
    return 0;
}

// Request: the folder, the name, the offset, then the chunk.
static int file_write(u32 length)
{
    int status = file_name(length, 5);
    return status < 0 ? status
                      : files_write(wire_read_u32(request), (const char *)request + 4,
                                    wire_read_u32(request + FILE_FIELDS_BYTES), request + FILE_FIELDS_BYTES + 4,
                                    length - FILE_FIELDS_BYTES - 4);
}

// Request: the folder, the name, and the file's size.
static int file_commit(u32 length)
{
    int status = length == FILE_FIELDS_BYTES + 4 ? file_name(length, 4) : -EINVAL;
    return status < 0 ? status
                      : files_commit(wire_read_u32(request), (const char *)request + 4,
                                     wire_read_u32(request + FILE_FIELDS_BYTES));
}

// Request: the folder and the name. Reply: the block runs the file's inode lists.
static int file_runs(u32 length, u8 *out, u32 *out_length)
{
    u32 runs = 0;
    int status = length == FILE_FIELDS_BYTES ? file_name(length, 0) : -EINVAL;
    if (status == 0)
    {
        status = files_runs(wire_read_u32(request), (const char *)request + 4, &runs);
    }

    if (status < 0)
    {
        return status;
    }

    wire_write_u32(out, runs);
    *out_length = 4;
    return 0;
}

// No request payload. Reply: the free bytes in OPL's partition.
static int file_space(u32 length, u8 *out, u32 *out_length)
{
    if (length != 0)
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u64 free_bytes = 0;
    int status = files_space(&free_bytes);
    if (status < 0)
    {
        return status;
    }

    wire_write_u64(out, free_bytes);
    *out_length = 8;
    return 0;
}

static int file_delete(u32 length)
{
    int status = length == FILE_FIELDS_BYTES ? file_name(length, 0) : -EINVAL;
    return status < 0 ? status : files_delete(wire_read_u32(request), (const char *)request + 4);
}

// The guard's refusals, -EACCES for Never and -ECANCELED for Confirm without a yes from the user, carry its
// reason, NUL-padded, so Loadout can show it.
static int guard_reply(int status, const char *reason, u8 *out, u32 *out_length)
{
    if (status == -EACCES || status == -ECANCELED)
    {
        memset(out, 0, PATHS_REASON_BYTES);
        memcpy(out, reason, strnlen(reason, PATHS_REASON_BYTES - 1));
        *out_length = PATHS_REASON_BYTES;
    }

    return status;
}

// PART_MAKE and PART_REMOVE. Request: the flags, for a new partition its size in MiB, and the name.
static int part_change(u32 command, u32 length, u8 *out, u32 *out_length)
{
    char reason[PATHS_REASON_BYTES] = "";
    int status = command == COMMAND_PART_MAKE ? parts_make_request(request, length, reason)
                                              : parts_remove_request(request, length, reason);
    return guard_reply(status, reason, out, out_length);
}

// OPL_MOVE and OPL_SWITCH. No reply payload, apart from a refusal's reason: the job then runs by itself.
static int opl_job(u32 command, u32 length, u8 *out, u32 *out_length)
{
    char reason[PATHS_REASON_BYTES] = "";
    int status = command == COMMAND_OPL_MOVE ? opljob_move(request, length, reason) : opljob_switch(request, length, reason);
    // A folder without safe room, and a size the disk has no place for, carry their reasons as the guard's refusals do.
    guard_reply(status == -EOVERFLOW || status == -EFBIG ? -EACCES : status, reason, out, out_length);
    return status;
}

// Request: the flags (with "all names", PATH_LIST's own) and the path, then the first entry wanted. Reply: the total,
// the count, the entries.
static int path_list(u32 length, u8 *out, u32 *out_length)
{
    u32 flags, total, count;
    const char *path;
    int status = paths_request(request, length, 4, 1, PATHS_LIST_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = paths_list(path, flags, wire_read_u32(request + PATHS_FIELDS_BYTES), out + 8, &total, &count);
    }

    if (status < 0)
    {
        return status;
    }

    wire_write_u32(out, total);
    wire_write_u32(out + 4, count);
    *out_length = 8 + count * PATHS_ENTRY_BYTES;
    return 0;
}

// Request: the flags and the path. Reply: the class of writing it, and the reason.
static int path_class(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    int status = paths_request(request, length, 0, 1, PATHS_CHANGE_FLAGS, &flags, &path);
    return status < 0 ? status : paths_class(path, out, out_length);
}

// Request: the flags and the path, the offset, and the bytes wanted. Reply: the bytes read.
static int path_read(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    int status = paths_request(request, length, 8, 1, PATHS_CHANGE_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = paths_read(path, wire_read_u32(request + PATHS_FIELDS_BYTES),
                            wire_read_u32(request + PATHS_FIELDS_BYTES + 4), out);
    }
    else
    {
        paths_end_transfer(); // any error closes the file a transfer on the stick keeps open
    }

    if (status < 0)
    {
        return status;
    }

    *out_length = (u32)status;
    return 0;
}

// Request: the flags (with the new card file flag, PATH_WRITE's and PATH_COMMIT's own) and the path, the offset, then the
// chunk.
static int path_write(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    char reason[PATHS_REASON_BYTES] = "";
    int status = paths_request(request, length, 5, 0, PATHS_WRITE_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = paths_write(path, flags, wire_read_u32(request + PATHS_FIELDS_BYTES), request + PATHS_FIELDS_BYTES + 4,
                             length - PATHS_FIELDS_BYTES - 4, reason);
    }
    else
    {
        paths_end_transfer();
    }

    return guard_reply(status, reason, out, out_length);
}

// Request: the flags (as PATH_WRITE's) and the path, then the file's size.
static int path_commit(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    char reason[PATHS_REASON_BYTES] = "";
    int status = paths_request(request, length, 4, 1, PATHS_COMMIT_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = paths_commit(path, flags, wire_read_u32(request + PATHS_FIELDS_BYTES), reason);
    }
    else
    {
        paths_end_transfer();
    }

    return guard_reply(status, reason, out, out_length);
}

// PATH_MKDIR and PATH_DELETE: the flags and the path. PATH_DELETE in steps replies how far it is (paths_delete_reply).
static int path_change(u32 command, u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    char reason[PATHS_REASON_BYTES] = "";
    int delete = command == COMMAND_PATH_DELETE;
    int status = paths_request(request, length, 0, 1, delete ? PATHS_DELETE_FLAGS : PATHS_CHANGE_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = delete ? paths_delete(path, flags, reason, out, out_length) : paths_mkdir(path, flags, reason);
    }
    else if (delete)
    {
        paths_tree_stop();
        paths_delete_stop();
    }

    return guard_reply(status, reason, out, out_length);
}

// Request: the flags and the path, then the new path in a second path field.
static int path_rename(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *from;
    const char *to = NULL;
    char reason[PATHS_REASON_BYTES] = "";
    int status = paths_request(request, length, PATHS_PATH_BYTES, 1, PATHS_CHANGE_FLAGS, &flags, &from);
    if (status == 0 && (to = paths_field(request + PATHS_FIELDS_BYTES)) == NULL)
    {
        status = -EINVAL;
    }

    if (status == 0)
    {
        status = paths_rename(from, to, flags, reason);
    }

    return guard_reply(status, reason, out, out_length);
}

// Request: the flags and the path, then created, modified and mode (paths_setinfo). No reply payload, apart from a
// refusal's reason.
static int path_setinfo(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    char reason[PATHS_REASON_BYTES] = "";
    int status = paths_request(request, length, PATHS_SETINFO_FIELDS, 1, PATHS_CHANGE_FLAGS, &flags, &path);
    if (status == 0)
    {
        status = paths_setinfo(path, flags, wire_read_u32(request + PATHS_FIELDS_BYTES),
                               wire_read_u32(request + PATHS_FIELDS_BYTES + 4), wire_read_u32(request + PATHS_FIELDS_BYTES + 8),
                               reason);
    }

    return guard_reply(status, reason, out, out_length);
}

// Request: the flags and the path, then "go on" (0 starts the count, 1 goes on with the count of the same path). Reply:
// the count so far (paths_tree_reply).
static int path_tree(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    int status = paths_request(request, length, 4, 1, PATHS_CHANGE_FLAGS, &flags, &path);
    if (status < 0)
    {
        paths_tree_stop();
        return status;
    }

    return paths_tree(path, wire_read_u32(request + PATHS_FIELDS_BYTES), out, out_length);
}

// No request payload. Reply: each slot's card (paths_card_info). The card commands wait while an install is open, as the
// PATH commands do.
static int card_info(u32 length, u8 *out, u32 *out_length)
{
    if (length != 0)
    {
        return -EINVAL;
    }

    return install_busy() ? -EBUSY : paths_card_info(out, out_length);
}

// Request: the flags and the slot (paths_card_request). No reply payload, apart from a refusal's reason.
static int card_format(u32 length, u8 *out, u32 *out_length)
{
    u32 flags, slot;
    char reason[PATHS_REASON_BYTES] = "";
    int status = paths_card_request(request, length, &flags, &slot);
    if (status == 0)
    {
        status = install_busy() ? -EBUSY : paths_card_format(flags, slot, reason);
    }

    return guard_reply(status, reason, out, out_length);
}

// Request: the flags (none) and the folder, then the first entry wanted. Reply: the page (browse_list).
static int path_browse(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    int status = paths_request(request, length, BROWSE_FIELDS, 1, 0, &flags, &path);
    return status < 0 ? status : browse_list(path, wire_read_u32(request + PATHS_FIELDS_BYTES), out, out_length);
}

// Request: the flags (none) and the folder, then the paths under it, each ending in a NUL. Reply: their classes
// (browse_classes).
static int path_classes(u32 length, u8 *out, u32 *out_length)
{
    u32 flags;
    const char *path;
    int status = paths_request(request, length, 0, 0, 0, &flags, &path);
    return status < 0 ? status
                      : browse_classes_of(path, request + PATHS_FIELDS_BYTES, length - PATHS_FIELDS_BYTES, out, out_length);
}

// Request: the offset, then the chunk.
static int elf_data(u32 length)
{
    return length > 4 ? upgrade_data(wire_read_u32(request), request + 4, length - 4) : -EINVAL;
}

static int install_begin_request(u32 length, u8 *out, u32 *out_length)
{
    if (length != INSTALL_BEGIN_REQUEST_BYTES)
    {
        return -EINVAL;
    }

    struct install_game game;
    memcpy(game.disc_id, request, INSTALL_DISC_ID_BYTES);
    memcpy(game.startup, request + 16, INSTALL_STARTUP_BYTES);
    memcpy(game.title, request + 76, INSTALL_TITLE_BYTES);
    game.layer0_sectors = wire_read_u32(request + 236);
    game.layer1_sectors = wire_read_u32(request + 240);
    game.disc_type = request[244];
    game.compat_flags = request[245];
    game.transfer_type = request[246];
    game.transfer_mode = request[247];
    game.flags = wire_read_u32(request + 248);
    // The text fields must end inside their space, apart from the title, which the header holds as it is.
    if (game.disc_id[INSTALL_DISC_ID_BYTES - 1] != '\0' || game.startup[INSTALL_STARTUP_BYTES - 1] != '\0')
    {
        return -EINVAL;
    }

    char name[GAMES_NAME_BYTES];
    u32 parts;
    memset(name, 0, sizeof(name));
    int status = install_begin(&game, name, &parts);
    if (status < 0)
    {
        return status;
    }

    memcpy(out, name, GAMES_NAME_BYTES);
    wire_write_u32(out + GAMES_NAME_BYTES, parts);
    *out_length = INSTALL_BEGIN_REPLY_BYTES;
    return 0;
}

static int install_status_request(u32 length, u8 *out, u32 *out_length)
{
    if (length != 0)
    {
        return -EINVAL;
    }

    u64 total, received, written;
    int status = install_status(&total, &received, &written);
    if (status == -ENOENT)
    {
        return status;
    }

    // The counts go out with a write error too, so the PC can say how far the copy got.
    wire_write_u64(out, total);
    wire_write_u64(out + 8, received);
    wire_write_u64(out + 16, written);
    *out_length = INSTALL_STATUS_REPLY_BYTES;
    return status;
}

// An install that failed answers with the first different MiB, when the check
// found one, and whether its partitions were removed.
static int install_end_request(u8 *out, u32 *out_length, status_report report)
{
    u32 bad_block = 0;
    int removed = 0;
    int status = install_end(report, &bad_block, &removed);
    if (status != 0)
    {
        wire_write_u32(out, bad_block);
        wire_write_u32(out + 4, (u32)removed);
        *out_length = 8;
    }

    return status;
}

// As INSTALL_END, but with a check the reply comes at once (a u32 1: the check
// is running; CHECK_STATUS says how it goes). A failure answers as INSTALL_END.
static int install_finish_request(u8 *out, u32 *out_length, status_report report)
{
    int removed = 0;
    int check_started = 0;
    int status = install_finish(report, &check_started, &removed);
    if (status != 0)
    {
        wire_write_u32(out, 0);
        wire_write_u32(out + 4, (u32)removed);
        *out_length = 8;
        return status;
    }

    wire_write_u32(out, (u32)check_started);
    *out_length = 4;
    return 0;
}

// The game's size, the bytes checked, 1 once the check ended, then how it ended:
// INSTALL_END's status, the first MiB that differs, whether a failed install was
// removed, and whether Loadout skipped the rest of the check.
static int write_check_status(u8 *out, u32 *out_length)
{
    struct install_check check;
    int status = install_check_status(&check);
    if (status != 0)
    {
        return status;
    }

    memset(out, 0, CHECK_STATUS_REPLY_BYTES);
    wire_write_u64(out, check.total);
    wire_write_u64(out + 8, check.checked);
    wire_write_u32(out + 16, (u32)check.ended);
    wire_write_u32(out + 20, (u32)check.status);
    wire_write_u32(out + 24, check.bad_block);
    wire_write_u32(out + 28, (u32)check.removed);
    wire_write_u32(out + 32, (u32)check.skipped);
    *out_length = CHECK_STATUS_REPLY_BYTES;
    return 0;
}

// A u32: 1 keeps the game without the rest of its check, 0 cancels the install.
// Answers as CHECK_STATUS, with how the install ended.
static int check_stop_request(u32 length, u8 *out, u32 *out_length, status_report report)
{
    if (length != 4)
    {
        return -EINVAL;
    }

    int status = install_check_stop(wire_read_u32(request) != 0, report);
    return status != 0 ? status : write_check_status(out, out_length);
}

// Whether Loadout has closed the connection whose socket is at context (paths_gone_call), as when it stopped waiting, or
// the PS2 is being left: either way nobody waits for the answer.
static int client_gone(void *context)
{
    return work_leaving() || wire_peer_gone(*(const int *)context);
}

int control_allowed(u32 command, int job)
{
    return !job || command == COMMAND_HELLO || command == COMMAND_OPL_STATUS || command == COMMAND_OPL_CANCEL;
}

enum look_work control_work(u32 command, const u8 *payload, u32 length)
{
    u32 first = length >= 4 ? wire_read_u32(payload) : 0;
    const u32 chosen = OPLJOB_FLAG_CHOSEN | OPLJOB_FLAG_CONFIRMED;
    switch (command)
    {
    case COMMAND_FILE_READ:
    case COMMAND_PATH_READ:
        return LOOK_READS;
    case COMMAND_REMOVE_INCOMPLETE:
    case COMMAND_DELETE_GAME:
    case COMMAND_UPDATE_GAME:
    case COMMAND_FILE_WRITE:
    case COMMAND_FILE_COMMIT:
    case COMMAND_FILE_DELETE:
    case COMMAND_ELF_SAVE:
    case COMMAND_PATH_WRITE:
    case COMMAND_PATH_COMMIT:
    case COMMAND_PATH_MKDIR:
    case COMMAND_PATH_DELETE:
    case COMMAND_PATH_RENAME:
    case COMMAND_CARD_FORMAT:
    case COMMAND_PATH_SETINFO:
    case COMMAND_PART_MAKE:
    case COMMAND_PART_REMOVE:
        return LOOK_CHANGES;
    case COMMAND_PART_REPAIR:
        // Without a yes from the user it only looks at the list.
        return (first & PARTS_FLAG_CONFIRMED) != 0 ? LOOK_CHANGES : LOOK_LISTS;
    case COMMAND_OPL_SWITCH:
        // Written with the answer: every other switch is a job.
        return (first & chosen) == chosen ? LOOK_CHANGES : LOOK_LISTS;
    case COMMAND_OPL_CANCEL:
        return first == OPLJOB_SETTLE ? LOOK_CHANGES : LOOK_LISTS;
    default:
        return LOOK_LISTS;
    }
}

int control_idle(u64 now, u64 last)
{
    return now - last >= IDLE_SECONDS * 1000000ull;
}

// The whole of a request's header or payload: while a job runs, it has 10 seconds in all.
static int receive(int fd, u8 *data, int length)
{
    return opljob_running() ? wire_receive_within(fd, data, length, OPLJOB_REQUEST_SECONDS)
                            : wire_receive_exactly(fd, data, length);
}

// Serves requests until the PC disconnects, sends something that is not this
// protocol, or stays idle. Returns the status line to show afterwards. While a
// game is installed, its data connection is served in the same wait, and while
// it is checked, the check goes on between requests; so does the job that changes OPL's partition (opljob.h). *hello_seen is set once a
// HELLO was taken: before that, every request but HELLO is refused.
static const char *serve_requests(int fd, status_report report, int *hello_seen)
{
    int greeted = 0;
    // When the PC was last heard: a job that runs keeps no silent connection open, as it would keep every other PC out.
    u64 heard = bench_now_microseconds();
    for (;;)
    {
        // Between two requests, never in one: Exit on the controller waits for the one that runs.
        if (work_leaving())
        {
            return STATUS_LEAVING_LINE;
        }

        opljob_tick(report);
        if (opljob_restart_due())
        {
            return STATUS_RESTARTING_LINE;
        }

        int working = opljob_running();
        fd_set readable;
        FD_ZERO(&readable);
        FD_SET(fd, &readable);
        int data = install_add_fds(&readable);
        int checking = install_checking();
        struct timeval wait = {0, checking ? 0 : opljob_wait_ms(IDLE_STEP_MS) * 1000};
        int ready = lwip_select((data > fd ? data : fd) + 1, &readable, NULL, NULL, &wait);
        // Quiet on both connections: a PC that is gone, or one that has forgotten this one.
        u64 now = bench_now_microseconds();
        heard = ready > 0 || checking ? now : heard;
        if (ready < 0 || control_idle(now, heard))
        {
            return STATUS_IDLE_LINE;
        }

        if (ready == 0)
        {
            if (checking && install_check_step(report))
            {
                disk_show_free();
            }

            continue;
        }

        install_serve_ready(&readable, report);
        if (!FD_ISSET(fd, &readable))
        {
            continue;
        }

        u8 header[HEADER_BYTES];
        if (receive(fd, header, sizeof(header)) < 0)
        {
            return LEFT;
        }

        u32 command = wire_read_u32(header + 4);
        u32 length = wire_read_u32(header + 8);
        if (wire_read_u32(header) != CONTROL_MAGIC || length > MAX_REQUEST_BYTES)
        {
            return STATUS_STRANGER_LINE;
        }

        if (length > 0 && receive(fd, request, (int)length) < 0)
        {
            return LEFT;
        }

        // A HELLO, whatever its version, is a PC's greeting: it turns the way back to its watchdog, or off (upgrade.h).
        // One that comes while the way back starts the saved Loadout Bay gets no answer, so no session begins that its
        // reset would cut.
        if (command == COMMAND_HELLO && upgrade_way_back_greet() < 0)
        {
            return STATUS_SAVED_COPY_LINE;
        }

        // The watchdog times the request's work, until its reply is ready: one with no progress for 10 minutes, as in a
        // driver call that never returns, starts the saved Loadout Bay of a copy ELF_SAVE hasn't saved. A handler whose
        // work may legitimately take longer stamps its progress at each step (upgrade_progress).
        upgrade_request_begin();
        u8 *out = reply + HEADER_BYTES;
        u32 out_length = 0;
        int status;
        // ELF_BEGIN, ELF_DATA, and ELF_RUN keep their form in every protocol version from 5 on, so
        // they follow any HELLO: a newer Loadout can always send a newer Loadout Bay.
        int upgrade = command == COMMAND_ELF_BEGIN || command == COMMAND_ELF_DATA || command == COMMAND_ELF_RUN;
        if (command != COMMAND_HELLO && !greeted && !(upgrade && *hello_seen))
        {
            status = -EPROTO;
        }
        else if (!control_allowed(command, working))
        {
            // Nothing of the commands' is open or mounted meanwhile, and nothing may be: the partitions are the job's.
            status = -EBUSY;
        }
        else
        {
            // PATH_TREE's count keeps its place in the folder walks between its requests: any other command ends it. A transfer
            // on the USB stick keeps its file open between its chunks: any other command closes it first, as it may change or
            // unmount what the file is on; PATH_READ and PATH_WRITE close it when they don't go on with it, and PATH_COMMIT
            // closes it itself, to answer a failed close of its own .part.
            // A folder's PATH_DELETE that paused keeps its place there too, and its folder open while it judges, so PATH_DELETE
            // ends the count itself when it doesn't go on.
            if (command != COMMAND_PATH_DELETE)
            {
                paths_delete_stop();
            }

            if (command != COMMAND_PATH_TREE && command != COMMAND_PATH_DELETE)
            {
                paths_tree_stop();
            }

            if (command != COMMAND_PATH_READ && command != COMMAND_PATH_WRITE && command != COMMAND_PATH_COMMIT)
            {
                paths_end_transfer();
            }

            // Told before it runs, as one may take minutes, such as a folder's delete.
            enum look_work work = control_work(command, request, length);
            if (work != LOOK_LISTS)
            {
                ui_files_begin(work);
            }

            switch (command)
            {
            case COMMAND_HELLO:
                status = hello(length, out, &out_length);
                greeted = status == 0;
                if (!*hello_seen)
                {
                    // Not at a later one, which only keeps the connection: a change of OPL's partition may have ended since.
                    opljob_end_seen();
                }

                *hello_seen = 1;
                break;
            case COMMAND_FREE_SPACE:
                status = free_space(length, out, &out_length);
                break;
            case COMMAND_LIST_GAMES:
                status = list_games(length, out, &out_length);
                break;
            case COMMAND_READ_ENTRY:
                status = read_entry(length, out, &out_length);
                break;
            case COMMAND_INSTALL_BEGIN:
                status = install_begin_request(length, out, &out_length);
                break;
            case COMMAND_INSTALL_STATUS:
                status = install_status_request(length, out, &out_length);
                break;
            case COMMAND_INSTALL_END:
                status = length == 0 ? install_end_request(out, &out_length, report) : -EINVAL;
                break;
            case COMMAND_INSTALL_FINISH:
                status = length == 0 ? install_finish_request(out, &out_length, report) : -EINVAL;
                break;
            case COMMAND_CHECK_STATUS:
                status = length == 0 ? write_check_status(out, &out_length) : -EINVAL;
                break;
            case COMMAND_CHECK_STOP:
                status = check_stop_request(length, out, &out_length, report);
                break;
            case COMMAND_REMOVE_INCOMPLETE:
                status = remove_incomplete(length);
                break;
            case COMMAND_READ_SECTORS:
                status = read_sectors(length, out, &out_length);
                break;
            case COMMAND_CHECKSUM_SECTORS:
                status = checksum_sectors(length, out, &out_length);
                break;
            case COMMAND_DELETE_GAME:
                status = delete_game(length);
                break;
            case COMMAND_UPDATE_GAME:
                status = update_game(length, out, &out_length);
                break;
            case COMMAND_FILE_LIST:
                status = file_list(length, out, &out_length);
                break;
            case COMMAND_FILE_READ:
                status = file_read(length, out, &out_length);
                break;
            case COMMAND_FILE_WRITE:
                status = file_write(length);
                break;
            case COMMAND_FILE_COMMIT:
                status = file_commit(length);
                break;
            case COMMAND_FILE_DELETE:
                status = file_delete(length);
                break;
            case COMMAND_ELF_BEGIN:
                status = length == 4 ? upgrade_begin(wire_read_u32(request)) : -EINVAL;
                break;
            case COMMAND_ELF_DATA:
                status = elf_data(length);
                break;
            case COMMAND_ELF_RUN:
                status = length == UPGRADE_TAG_BYTES ? upgrade_prepare_run(request) : -EINVAL;
                break;
            case COMMAND_ELF_SAVE:
                status = length == 0 ? upgrade_save() : -EINVAL;
                break;
            case COMMAND_FILE_RUNS:
                status = file_runs(length, out, &out_length);
                break;
            case COMMAND_FILE_SPACE:
                status = file_space(length, out, &out_length);
                break;
            case COMMAND_CONSOLE_INFO:
                status = length == 0 ? paths_console_info(out, &out_length) : -EINVAL;
                break;
            case COMMAND_PATH_LIST:
                status = path_list(length, out, &out_length);
                break;
            case COMMAND_PATH_CLASS:
                status = path_class(length, out, &out_length);
                break;
            case COMMAND_PATH_READ:
                status = path_read(length, out, &out_length);
                break;
            case COMMAND_PATH_WRITE:
                status = path_write(length, out, &out_length);
                break;
            case COMMAND_PATH_COMMIT:
                status = path_commit(length, out, &out_length);
                break;
            case COMMAND_PATH_MKDIR:
            case COMMAND_PATH_DELETE:
                status = path_change(command, length, out, &out_length);
                break;
            case COMMAND_PATH_RENAME:
                status = path_rename(length, out, &out_length);
                break;
            case COMMAND_PATH_TREE:
                status = path_tree(length, out, &out_length);
                break;
            case COMMAND_CARD_INFO:
                status = card_info(length, out, &out_length);
                break;
            case COMMAND_CARD_FORMAT:
                status = card_format(length, out, &out_length);
                break;
            case COMMAND_PATH_SETINFO:
                status = path_setinfo(length, out, &out_length);
                break;
            case COMMAND_PATH_BROWSE:
                status = path_browse(length, out, &out_length);
                break;
            case COMMAND_PATH_CLASSES:
                status = path_classes(length, out, &out_length);
                break;
            case COMMAND_PLACE_SPACE:
                // The stick's count stamps its progress for the watchdog at each step, and stops at the next once Loadout
                // has closed the connection, as after its 2 minutes (paths_stick_count).
                status = browse_place_space(request, length, out, &out_length, client_gone, &fd);
                break;
            case COMMAND_PART_LIST:
                status = length == 0 ? parts_reply(out, &out_length) : -EINVAL;
                break;
            case COMMAND_PART_MAKE:
            case COMMAND_PART_REMOVE:
                status = part_change(command, length, out, &out_length);
                break;
            case COMMAND_PART_REPAIR:
                status = parts_repair_request(request, length, out, &out_length);
                break;
            case COMMAND_OPL_MOVE:
            case COMMAND_OPL_SWITCH:
                status = opl_job(command, length, out, &out_length);
                break;
            case COMMAND_OPL_STATUS:
                status = opljob_status(length, out, &out_length);
                break;
            case COMMAND_OPL_CANCEL:
                status = opljob_cancel(request, length);
                break;
            default:
                status = -ENOSYS;
                break;
            }

            if (work != LOOK_LISTS)
            {
                ui_files_end();
            }

            // An error of the hard disk's stays in the partition's mount, and would be the next command's too (files.h). An
            // open install, whose bytes go to the disk meanwhile, is left alone.
            if (!install_busy() && !opljob_running())
            {
                paths_after_error(status);
            }

            // Before the reply: once it has an install's answer, Loadout starts sending and the disk is busy.
            if (command == COMMAND_INSTALL_BEGIN || command == COMMAND_INSTALL_END || command == COMMAND_REMOVE_INCOMPLETE
                || command == COMMAND_DELETE_GAME || command == COMMAND_CHECK_STOP || command == COMMAND_PART_MAKE
                || command == COMMAND_PART_REMOVE || command == COMMAND_PART_REPAIR
                || (command == COMMAND_INSTALL_FINISH && !install_checking()))
            {
                disk_show_free();
            }
        }

        upgrade_request_end();
        wire_write_u32(reply, CONTROL_MAGIC);
        wire_write_u32(reply + 4, (u32)status);
        wire_write_u32(reply + 8, out_length);
        // Asked before the reply, which such a PC may never take: told once, it is of this install alone.
        int quiet = (command == COMMAND_INSTALL_END || command == COMMAND_INSTALL_FINISH) && install_data_quiet();
        if (wire_send_all(fd, reply, (int)(HEADER_BYTES + out_length)) < 0)
        {
            return LEFT;
        }

        // The game's bytes stopped 30 seconds ago without an end: the PC is gone, and 30 more would only keep the next one out.
        if (quiet)
        {
            return LEFT;
        }

        if (upgrade_run_pending())
        {
            return STATUS_NEW_BAY_LINE;
        }

        heard = bench_now_microseconds();
    }
}

// An install that Loadout leaves open is removed, and OPL's
// partition is unmounted, so its files are all on the disk; the
// screen then shows the room left in it, which the session's cards,
// artwork, apps or Loadout Bay update may have taken. A game left during
// its check is whole, so its check runs to the end, as it did when
// the check answered INSTALL_END. The console's setup is forgotten,
// so a memory card or USB stick changed meanwhile is seen next time.
// A connection that never sent a HELLO did nothing, so none of the
// above is needed: one the way back turned away as it starts the saved
// Loadout Bay (upgrade.h) touches no file while the IOP is reset. The job that changes
// OPL's partition (opljob.h) goes on without the PC, and what is mounted then is its own.
static const char *serve_session(int fd, status_report report, int *hello_seen)
{
    const char *result = serve_requests(fd, report, hello_seen);
    if (!*hello_seen || opljob_running())
    {
        return result;
    }

    if (install_checking())
    {
        install_check_finish(report);
        disk_show_free();
    }

    if (install_busy())
    {
        install_abort();
        disk_show_free();
    }

    // Timed as a request: paths_close deletes a .part the connection left, which may be on the stick.
    upgrade_request_begin();
    paths_close();
    if (!work_leaving())
    {
        files_show_space();
    }

    upgrade_request_end();
    // Loadout is done, and a game is there to play: how, rather than that Loadout left. Not after an install that didn't end well.
    return result == LEFT && install_last_whole() ? STATUS_PLAY_LINE : result;
}

void control_serve_ready(fd_set *readable, status_report report)
{
    if (!FD_ISSET(listener, readable))
    {
        return;
    }

    struct sockaddr_in peer;
    socklen_t peer_length = sizeof(peer);
    int client = lwip_accept(listener, (struct sockaddr *)&peer, &peer_length);
    if (client < 0)
    {
        return;
    }

    // Each reply goes out whole at once. With Nagle's algorithm, lwIP held back a reply's last, short frame until the PC
    // had acknowledged everything before it, and Windows delays acknowledging an odd last frame: about 47 ms (up to
    // 200 ms) on every such reply, such as each 16 KiB one. The PC sends one request at a time, so there is nothing to
    // gather. It needs the SMAP driver's refill (third_party/ps2sdk-smap): with ps2sdk's own, a third full frame sent at
    // once waited for lwIP's retransmission in PCSX2.
    int no_delay = 1;
    lwip_setsockopt(client, IPPROTO_TCP, TCP_NODELAY, &no_delay, sizeof(no_delay));

    // s_addr is in network byte order, so its bytes are already in display order.
    const unsigned char *address = (const unsigned char *)&peer.sin_addr.s_addr;
    char from[32];
    snprintf(from, sizeof(from), "From %u.%u.%u.%u", address[0], address[1], address[2], address[3]);
    if (!opljob_running())
    {
        report(STATUS_CONNECTED, from, STATUS_NO_PROGRESS);
    }

    int hello_seen = 0;
    const char *end = serve_session(client, report, &hello_seen);
    lwip_close(client);
    if (upgrade_run_pending() && !work_leaving())
    {
        report(STATUS_UPDATING, NULL, STATUS_NO_PROGRESS);
        // Gives lwIP time to deliver the last reply before the IOP reset ends the network.
        sleep(1);
        // Leave, chosen meanwhile, goes to the menu, as the TV said, not to the new Loadout Bay.
        if (!work_leaving())
        {
            upgrade_run();
            report(STATUS_UPDATE_FAILED, NULL, STATUS_NO_PROGRESS);
            work_end();
            SleepThread();
        }
    }

    // The PC that watched the change of OPL's partition has been told, and looks for the copy started now.
    opljob_restart(report);
    // Not while a job runs, nor over how one ended until the next PC.
    if (!opljob_show(report))
    {
        report(STATUS_READY, end, STATUS_NO_PROGRESS);
    }
}
