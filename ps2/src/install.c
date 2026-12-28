// Partition creation and the header write have no POSIX form, so this file
// calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "install.h"
#include "bench.h"
#include "disk.h"
#include "games.h"
#include "jail.h"
#include "layout.h"
#include "loadout-hdd.h"
#include "setup.h"
#include "upgrade.h"
#include "wire.h"

#include <ctype.h>
#include <errno.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

#include <fileXio_rpc.h>

#define CD_SECTOR_BYTES 2048
#define BYTES_PER_MB 1048576u
#define BYTES_PER_GB 1073741824ull
#define RATE_AFTER_MICROSECONDS 2000000u
#define DATA_IDLE_SECONDS 30
// How long one turn at a block that is still coming takes, but for its last wait, before Loadout's requests get theirs.
#define BLOCK_PAUSE_MS 500
#define BLOCK_TURN_MICROSECONDS 2000000u

// The HDLoader header: 1024 bytes, 1 MB + 4 KB into the main partition, where
// Open PS2 Loader and other HDLoader tools look for it.
#define HEADER_OFFSET 0x100000
#define HEADER_BYTES 1024
#define HEADER_MAGIC 0xDEADFEEDu
#define HEADER_VERSION 1
#define HEADER_TITLE 8
#define HEADER_COMPAT_FLAGS 169
#define HEADER_TRANSFER_TYPE 170
#define HEADER_TRANSFER_MODE 171
#define HEADER_STARTUP 172
#define HEADER_LAYER1_START 232
#define HEADER_DISC_TYPE 236
#define HEADER_PART_COUNT 240
#define HEADER_PARTS 244
#define HEADER_PART_BYTES 12

// The disc types UPDATE_GAME may set, as the header stores them.
#define DISC_TYPE_CD 0x12
#define DISC_TYPE_CDDA 0x13
#define DISC_TYPE_DVD 0x14

// A main partition name keeps at most 14 characters of the title.
#define NAME_TITLE_CHARACTERS 14
#define NAME_MAX_LENGTH 32
#define DISC_ID_MAX_LENGTH 10

static int listener = -1;

// The open install. The header is built when the partitions are made and
// written only after the last byte is on the disk.
static int active;
static int partition = -1;
static int client = -1;
static char partition_name[NAME_MAX_LENGTH + 1];
static u64 total_bytes, received_bytes;
static int receive_error;
// The last end of an install waited DATA_IDLE_SECONDS for bytes that never came (install_data_quiet).
static int data_quiet;
static int last_whole;
// The block being received, NULL between two, and the bytes of it that are here: a PC that pauses in the middle of one,
// as for a file that comes from the cloud, goes on with it at its next bytes.
static u8 *block;
static u32 block_filled, block_wanted;
// Set once the data connection is accepted: an install takes no second one.
static int data_accepted;
static u32 reported_mb;
static u64 data_started;
static u8 header[HEADER_BYTES] __attribute__((aligned(64)));

// Where the game's bytes go, kept for the check, which reads them back the same way.
static struct disk_part plan[DISK_MAX_PARTS];
static u32 plan_count;

// The PC sends one CRC-32C per MiB of the game after its last byte.
static int checking;
static u32 checksum_count;
static u32 checksum_bytes_received;
static u32 checksums[INSTALL_MAX_CHECKSUMS];
static u8 read_back[DISK_CHUNK_BYTES] __attribute__((aligned(64)));
static u32 crc_table[4][256];

#define CHECK_STEP_CHUNKS 16

static struct
{
    int running;
    u32 part, done, block, in_block, crc, reported;
    u64 read;
} check;

// How the check INSTALL_FINISH started ended, kept until the next install begins.
static struct
{
    int known;
    int status;
    u32 bad_block;
    int removed;
    int skipped;
    u64 read;
} check_result;

int install_open(void)
{
    listener = wire_open_socket(SOCK_STREAM, INSTALL_DATA_PORT);
    return listener >= 0 ? 0 : -1;
}

// PP.<disc ID>.HDL.<title>, keeping the first 14 characters of the title and
// turning every one that is not a letter, a digit, or '_' into '_', the form
// other HDLoader tools use too. A character outside ASCII becomes one '_'.
static void make_name(const struct install_game *game, char *name)
{
    int length = snprintf(name, NAME_MAX_LENGTH + 1, "PP.%s.HDL.", game->disc_id);
    int characters = 0;
    for (int i = 0; i < INSTALL_TITLE_BYTES && game->title[i] != '\0' && characters < NAME_TITLE_CHARACTERS; i++)
    {
        unsigned char c = (unsigned char)game->title[i];
        // UTF-8 continuation bytes belong to the character before them.
        if ((c & 0xC0) == 0x80)
        {
            continue;
        }

        name[length++] = c < 0x80 && (isalnum(c) || c == '_') ? (char)c : '_';
        characters++;
    }

    name[length] = '\0';
}

static int valid_disc_id(const char *disc_id)
{
    size_t length = strnlen(disc_id, INSTALL_DISC_ID_BYTES);
    if (length == 0 || length > DISC_ID_MAX_LENGTH)
    {
        return 0;
    }

    for (size_t i = 0; i < length; i++)
    {
        if (!isalnum((unsigned char)disc_id[i]) && disc_id[i] != '-' && disc_id[i] != '_')
        {
            return 0;
        }
    }

    return 1;
}

// The driver returns sector numbers in an int, so a disk over 1 TiB comes back
// negative. Its errors are small negative errno values.
static int is_driver_error(int result)
{
    return result < 0 && result > -4096;
}

// The driver refuses a part with -EINVAL when the partition list ends off a
// 128 MB boundary (a tool that makes 8 MB partitions can leave it so): there is
// no room at the end of the list, though a smaller part may still fit in a gap.
static int no_room_as_enospc(int result)
{
    return result == -EINVAL ? -ENOSPC : result;
}

// Writes HEADER_BYTES at the header's place in an open main partition.
static int write_header_area(int fd, const u8 *data)
{
    int result = fileXioLseek(fd, HEADER_OFFSET, SEEK_SET);
    if (result >= 0)
    {
        result = fileXioWrite(fd, (void *)data, HEADER_BYTES);
    }

    return result < 0 ? result : result == HEADER_BYTES ? 0 : -EIO;
}

// Creates the main partition and its sub-partitions: each part takes
// layout_choose's size, or one size smaller each time the disk has no room for
// it. Returns the open partition or a negative errno.
static int create_partitions(const char *name, u32 sectors, unsigned long long apa_end)
{
    int max_part_sectors = fileXioDevctl("hdd0:", HDIOC_MAXSECTOR, NULL, 0, NULL, 0);
    if (is_driver_error(max_part_sectors) || max_part_sectors == 0)
    {
        return -EIO;
    }

    int size = layout_choose(sectors, (unsigned int)max_part_sectors, 0);
    int fd;
    for (;;)
    {
        char path[64];
        snprintf(path, sizeof(path), "hdd0:%s,,,%s,HDL", name, layout_size_name(size));
        // FIO_O_EXCL: a partition of the name the check before this didn't find is -EEXIST, never written over.
        fd = no_room_as_enospc(fileXioOpen(path, FIO_O_RDWR | FIO_O_CREAT | FIO_O_EXCL));
        if (fd != -ENOSPC || size == 0)
        {
            break;
        }

        size--;
    }

    if (fd == LOADOUT_HDD_CHANGE_HELD)
    {
        // The disk may take it the next time: then it is gone again at once, and nothing waits.
        char path[48];
        snprintf(path, sizeof(path), "hdd0:%s", name);
        fd = loadout_hdd_undone(fd, fileXioRemove(path));
    }

    if (fd < 0)
    {
        return fd;
    }

    // A game removed from this place can have left its header behind. It is cleared before the sub-partitions are made:
    // a power cut then leaves the old header under the new game's name only between the driver's making of the main
    // partition and this write, milliseconds instead of the time all the pieces take. First the partition is seen to be
    // within the limit, as nothing past it may be written.
    static u8 zeros[HEADER_BYTES] __attribute__((aligned(64)));
    int placed = jail_check_partition(fd, apa_end);
    int status = placed < 0 ? placed : write_header_area(fd, zeros);
    u32 left = sectors - (layout_capacity(size, 0) < sectors ? layout_capacity(size, 0) : sectors);
    for (int part = 1; left > 0 && status >= 0; part++)
    {
        size = layout_choose(left, (unsigned int)max_part_sectors, part);
        for (;;)
        {
            const char *size_name = layout_size_name(size);
            status = no_room_as_enospc(
                fileXioIoctl2(fd, HIOCADDSUB, (void *)size_name, strlen(size_name) + 1, NULL, 0));
            if (status != -ENOSPC || size == 0)
            {
                break;
            }

            size--;
        }

        left -= layout_capacity(size, part) < left ? layout_capacity(size, part) : left;
    }

    if (status < 0)
    {
        fileXioClose(fd);
        char path[48];
        snprintf(path, sizeof(path), "hdd0:%s", name);
        status = loadout_hdd_undone(status, fileXioRemove(path));
        // The driver's -EFBIG: more than 64 sub-partitions, as on a disk whose
        // free space is in too many small pieces for this game.
        return placed == 0 && status == -EFBIG ? -ENOSPC : status;
    }

    return fd;
}

// The driver can place a part past where new partitions must end (setup_apa_limit:
// past an APA-Jail disk's APA area, over the partitions after it, or past the
// 128 GiB Sony's software reads; apa_end 0: anywhere). The driver writes a part's
// header, and the empty partitions that align it, before Loadout Bay can see
// where the part went, so the game is checked before its partitions are made:
// -EFBIG when its parts, the sizes create_partitions picks each added at the end
// of the list, would end past apa_end. A part that goes into an empty partition
// instead only ends the list sooner.
static int check_room_in_apa_area(u32 sectors, unsigned long long apa_end)
{
    if (apa_end == 0)
    {
        return 0;
    }

    int max_part_sectors = fileXioDevctl("hdd0:", HDIOC_MAXSECTOR, NULL, 0, NULL, 0);
    if (is_driver_error(max_part_sectors) || max_part_sectors == 0)
    {
        return -EIO;
    }

    // The list runs from sector 0, empty partitions, sub-partitions and the holes a repair
    // (PART_REPAIR) or another tool left included.
    struct jail_room room;
    int status = jail_walk(0, &room);
    if (status < 0)
    {
        return status;
    }

    unsigned long long end = room.end;
    u32 left = sectors;
    for (int part = 0; part == 0 || left > 0; part++)
    {
        int size = layout_choose(left, (unsigned int)max_part_sectors, part);
        u32 capacity = layout_capacity(size, part);
        end = jail_append(end, (unsigned long long)capacity * 4 + layout_reserved_sectors(part));
        left -= capacity < left ? capacity : left;
    }

    return end > apa_end ? -EFBIG : 0;
}

// Fills the header and the write plan from the partitions as the driver made
// them: each part's first game sector, its first data sector on the disk, and
// the bytes of game data it holds.
static int plan_parts(int fd, const struct install_game *game, struct disk_part *parts, u32 *count)
{
    u32 sectors = game->layer0_sectors + game->layer1_sectors;
    int subs = fileXioIoctl2(fd, HIOCNSUB, NULL, 0, NULL, 0);
    if (subs < 0 || subs + 1 > DISK_MAX_PARTS)
    {
        return subs < 0 ? subs : -ENOSPC;
    }

    memset(header, 0, sizeof(header));
    wire_write_u32(header, HEADER_MAGIC);
    header[6] = HEADER_VERSION;
    memcpy(header + HEADER_TITLE, game->title, INSTALL_TITLE_BYTES);
    header[HEADER_COMPAT_FLAGS] = game->compat_flags;
    header[HEADER_TRANSFER_TYPE] = game->transfer_type;
    header[HEADER_TRANSFER_MODE] = game->transfer_mode;
    memcpy(header + HEADER_STARTUP, game->startup, INSTALL_STARTUP_BYTES);
    wire_write_u32(header + HEADER_LAYER1_START, game->layer1_sectors > 0 ? game->layer0_sectors - 16 : 0);
    wire_write_u32(header + HEADER_DISC_TYPE, game->disc_type);
    wire_write_u32(header + HEADER_PART_COUNT, (u32)subs + 1);

    u32 placed = 0;
    for (u32 i = 0; i <= (u32)subs; i++)
    {
        int start = fileXioIoctl2(fd, HIOCGETPARTSTART, &i, sizeof(i), NULL, 0);
        int length = fileXioIoctl2(fd, HIOCGETSIZE, &i, sizeof(i), NULL, 0);
        if (is_driver_error(start) || is_driver_error(length))
        {
            return -EIO;
        }

        u32 reserved = layout_reserved_sectors((int)i);
        u32 in_part = ((u32)length - reserved) / 4;
        if (in_part > sectors - placed)
        {
            in_part = sectors - placed;
        }

        u8 *spec = header + HEADER_PARTS + i * HEADER_PART_BYTES;
        wire_write_u32(spec, placed);
        wire_write_u32(spec + 4, (u32)start + reserved);
        wire_write_u32(spec + 8, in_part * CD_SECTOR_BYTES);
        parts[i].first_sector = reserved;
        parts[i].sectors = in_part * 4;
        placed += in_part;
    }

    *count = (u32)subs + 1;
    return placed == sectors ? 0 : -ENOSPC;
}

// A connection left waiting from before this install would otherwise be taken for its data.
static void refuse_waiting_connections(void)
{
    for (;;)
    {
        fd_set readable;
        FD_ZERO(&readable);
        FD_SET(listener, &readable);
        struct timeval none = {0, 0};
        if (lwip_select(listener + 1, &readable, NULL, NULL, &none) <= 0)
        {
            return;
        }

        int waiting = lwip_accept(listener, NULL, NULL);
        if (waiting < 0)
        {
            return;
        }

        lwip_close(waiting);
    }
}

// Removes a partition by name, with its sub-partitions.
static int remove_partition(const char *name)
{
    char path[48];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    return fileXioRemove(path);
}

// Removes every copy of this game that has no header, such as one cut off by a
// power loss, so a new install replaces it. A whole copy stays, and
// games_check_new then refuses the install.
static int remove_unfinished_copies(const char *disc_id)
{
    char names[4][PARTS_NAME_BYTES];
    int count = games_find(disc_id, names, 4);
    for (int i = 0; i < count; i++)
    {
        int status = install_remove_incomplete(names[i]);
        if (status < 0 && status != -EPERM)
        {
            return status;
        }
    }

    return count < 0 ? count : 0;
}

// Ends the data connection. A block cut short is not written, as without its last bytes the game is incomplete anyway: its
// buffer goes back empty, or the writer would be waited for without end (disk_drain).
static void close_client(void)
{
    if (block != NULL)
    {
        disk_submit(block, 0);
        block = NULL;
    }

    if (client >= 0)
    {
        lwip_close(client);
        client = -1;
    }
}

static void close_install(void)
{
    close_client();
    if (partition >= 0)
    {
        disk_stop();
        fileXioClose(partition);
        partition = -1;
    }

    active = 0;
}

int install_begin(const struct install_game *game, char *name, u32 *parts)
{
    if (active)
    {
        return -EBUSY;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    u64 sectors = (u64)game->layer0_sectors + game->layer1_sectors;
    if (!valid_disc_id(game->disc_id) || game->startup[0] == '\0' || game->title[0] == '\0' || sectors == 0
        || sectors > 0xFFFFFFFFu || (game->layer1_sectors > 0 && game->layer0_sectors <= 16))
    {
        return -EINVAL;
    }

    u64 bytes = sectors * CD_SECTOR_BYTES;
    u32 blocks = (u32)((bytes + INSTALL_CHECK_BLOCK_BYTES - 1) / INSTALL_CHECK_BLOCK_BYTES);
    // No PS2 disc is near the 16 GiB the check covers, so such a request cannot be a game.
    if ((game->flags & INSTALL_FLAG_CHECK) != 0 && blocks > INSTALL_MAX_CHECKSUMS)
    {
        return -EINVAL;
    }

    make_name(game, partition_name);
    int status = remove_unfinished_copies(game->disc_id);
    if (status == 0)
    {
        status = games_check_new(partition_name, game->disc_id);
    }

    if (status < 0)
    {
        return status;
    }

    // Where new partitions must end, read only: an APA-Jail disk's APA area, and
    // 128 GiB on a disk Sony's 28-bit software reads. With an APA-Jail mark but no
    // APA area to read, no place is known to be safe (-EFBIG).
    unsigned long long apa_end;
    status = setup_apa_limit(&apa_end, NULL);
    if (status >= 0)
    {
        status = check_room_in_apa_area((u32)sectors, apa_end);
    }

    if (status < 0)
    {
        return status;
    }

    partition = create_partitions(partition_name, (u32)sectors, apa_end);
    if (partition < 0)
    {
        status = partition;
        partition = -1;
        return status;
    }

    // Past that end, the game is removed below like any install that fails here.
    status = jail_check_partition(partition, apa_end);
    if (status == 0)
    {
        status = plan_parts(partition, game, plan, parts);
        plan_count = *parts;
    }

    if (status == 0)
    {
        status = disk_start(partition, plan, (int)*parts);
    }

    if (status < 0)
    {
        fileXioClose(partition);
        partition = -1;
        remove_partition(partition_name);
        return status;
    }

    refuse_waiting_connections();
    check_result.known = 0;
    total_bytes = bytes;
    checking = (game->flags & INSTALL_FLAG_CHECK) != 0;
    checksum_count = checking ? blocks : 0;
    checksum_bytes_received = 0;
    received_bytes = 0;
    receive_error = 0;
    data_accepted = 0;
    reported_mb = 0;
    active = 1;
    snprintf(name, NAME_MAX_LENGTH + 1, "%s", partition_name);
    return 0;
}

int install_add_fds(fd_set *set)
{
    if (!active || (data_accepted && client < 0))
    {
        return -1;
    }

    int fd = client >= 0 ? client : listener;
    FD_SET(fd, set);
    return fd;
}

// "1.24 of 4.37 GB", with 1 GB = 1024 MB, and a suffix. Rounded, as Loadout rounds its own figures.
static const char *format_progress(char *text, int size, u32 mb, const char *suffix)
{
    u32 done = (mb * 100u + 512u) / 1024u;
    u32 total = (u32)((total_bytes * 100u + BYTES_PER_GB / 2u) / BYTES_PER_GB);
    snprintf(text, size, "%u.%02u of %u.%02u GB%s", (unsigned)(done / 100u), (unsigned)(done % 100u),
             (unsigned)(total / 100u), (unsigned)(total % 100u), suffix);
    return text;
}

static int permille(u32 mb)
{
    u32 total = (u32)(total_bytes / BYTES_PER_MB);
    return total == 0 ? 0 : (int)((u64)mb * 1000 / total);
}

static void report_progress(status_report report)
{
    u32 mb = (u32)(disk_written() / BYTES_PER_MB);
    if (mb == reported_mb && received_bytes < total_bytes)
    {
        return;
    }

    reported_mb = mb;
    // The average since the data began; the first moments would only give a wild number.
    char rate[24] = "";
    u64 elapsed = bench_now_microseconds() - data_started;
    if (elapsed >= RATE_AFTER_MICROSECONDS)
    {
        // Rounded, as Loadout rounds its own figure.
        u64 tenths = (disk_written() * 10u * 1000000u / BYTES_PER_MB + elapsed / 2) / elapsed;
        snprintf(rate, sizeof(rate), " \xC2\xB7 %u.%u MB/s", (unsigned)(tenths / 10u), (unsigned)(tenths % 10u));
    }

    char detail[48];
    report(STATUS_INSTALLING, format_progress(detail, sizeof(detail), mb, rate), permille(mb));
}

// After the game's last byte come its checksums, when the install is checked.
static int receive_checksums(void)
{
    u32 want = checksum_count * 4 - checksum_bytes_received;
    int count = wire_receive_some(client, (u8 *)checksums + checksum_bytes_received, (int)want, 0);
    if (count == 0)
    {
        return 0;
    }

    if (count < 0)
    {
        close_client();
        return -1;
    }

    checksum_bytes_received += (u32)count;
    if (checksum_bytes_received == checksum_count * 4)
    {
        close_client();
        return -1;
    }

    return 0;
}

// Receives one block and queues it for the disk. A block is taken whole, as
// in the speed test: one select per block keeps the receive rate up, and the
// PC never holds the data back while it waits for a control reply, so a
// control request waits at most one block. A PC that stops in the middle of one
// keeps it: after BLOCK_TURN_MICROSECONDS the turn ends, so Loadout's requests are still
// answered, and a PC that says nothing on either connection is found gone by
// the wait for both (control.c). Returns -1 once the data connection is closed.
static int receive_some(void)
{
    if (received_bytes >= total_bytes)
    {
        return receive_checksums();
    }

    u64 left = total_bytes - received_bytes;
    u32 want = left < DISK_CHUNK_BYTES ? (u32)left : DISK_CHUNK_BYTES;
    if (block == NULL)
    {
        block = disk_next_buffer();
        block_filled = 0;
        block_wanted = want;
    }

    u64 turn = bench_now_microseconds();
    while (block_filled < block_wanted)
    {
        int count = wire_receive_some(client, block + block_filled, (int)(block_wanted - block_filled), BLOCK_PAUSE_MS);
        if (count < 0)
        {
            close_client();
            return -1;
        }

        block_filled += (u32)count;
        received_bytes += (u64)count;
        if (block_filled < block_wanted && bench_now_microseconds() - turn >= BLOCK_TURN_MICROSECONDS)
        {
            return 0;
        }
    }

    u8 *whole = block;
    block = NULL;
    receive_error = disk_submit(whole, block_filled);

    // Every byte is here and no checksums follow, or the disk failed: nothing more is read.
    if ((received_bytes >= total_bytes && !checking) || receive_error != 0)
    {
        close_client();
        return -1;
    }

    return 0;
}

void install_serve_ready(fd_set *readable, status_report report)
{
    if (!active)
    {
        return;
    }

    if (client < 0 && FD_ISSET(listener, readable))
    {
        client = lwip_accept(listener, NULL, NULL);
        if (client >= 0)
        {
            data_accepted = 1;
            data_started = bench_now_microseconds();
            report(STATUS_INSTALLING, NULL, 0);
        }

        return;
    }

    if (client >= 0 && FD_ISSET(client, readable))
    {
        receive_some();
        report_progress(report);
    }
}

int install_status(u64 *total, u64 *received, u64 *written)
{
    if (!active)
    {
        return -ENOENT;
    }

    *total = total_bytes;
    *received = received_bytes;
    *written = disk_written();
    return receive_error != 0 ? receive_error : disk_error();
}

// CRC-32C (Castagnoli, reflected 0x82F63B78), four bytes a step, the same
// sum the PC takes with its CPU's CRC32 instruction.
static void crc_init(void)
{
    if (crc_table[0][1] != 0)
    {
        return;
    }

    for (u32 i = 0; i < 256; i++)
    {
        u32 crc = i;
        for (int bit = 0; bit < 8; bit++)
        {
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0x82F63B78u : 0);
        }

        crc_table[0][i] = crc;
    }

    for (u32 i = 0; i < 256; i++)
    {
        for (int t = 1; t < 4; t++)
        {
            crc_table[t][i] = (crc_table[t - 1][i] >> 8) ^ crc_table[0][crc_table[t - 1][i] & 0xFF];
        }
    }
}

// Updates a running CRC without the final inversion. data is 4-byte aligned
// and length a multiple of 4: the game is read in whole sectors.
static u32 crc_update(u32 crc, const u8 *data, u32 length)
{
    const u32 *words = (const u32 *)data;
    for (u32 i = 0; i < length / 4; i++)
    {
        crc ^= words[i];
        crc = crc_table[3][crc & 0xFF] ^ crc_table[2][(crc >> 8) & 0xFF] ^ crc_table[1][(crc >> 16) & 0xFF]
              ^ crc_table[0][crc >> 24];
    }

    return crc;
}

// The check reads the game back from the disk, part by part as it was written,
// and compares the CRC-32C of each MiB with the one the PC sent. It goes a chunk
// at a time, so the check INSTALL_FINISH starts runs between Loadout's requests:
// Loadout can ask how far it is, skip it, or cancel the install meanwhile.
static void check_start(void)
{
    crc_init();
    check.running = 1;
    check.part = 0;
    check.done = 0;
    check.block = 0;
    check.in_block = 0;
    check.crc = 0xFFFFFFFFu;
    check.reported = 0xFFFFFFFFu;
    check.read = 0;
}

// Checks the next chunk. Returns 0 while there is more, 1 once the whole game
// matched, or a negative errno (-EILSEQ with *bad_block for a MiB that differs).
static int check_chunk(status_report report, u32 *bad_block)
{
    while (check.part < plan_count && check.done >= plan[check.part].sectors)
    {
        check.part++;
        check.done = 0;
    }

    if (check.part >= plan_count)
    {
        if (check.in_block > 0 && ~check.crc != checksums[check.block])
        {
            *bad_block = check.block;
            return -EILSEQ;
        }

        return 1;
    }

    u32 sectors = plan[check.part].sectors - check.done;
    if (sectors > DISK_CHUNK_BYTES / DISK_SECTOR_BYTES)
    {
        sectors = DISK_CHUNK_BYTES / DISK_SECTOR_BYTES;
    }

    int status = disk_read(partition, check.part, plan[check.part].first_sector + check.done, sectors, read_back);
    if (status < 0)
    {
        return status;
    }

    // A MiB can span two reads, and two parts.
    u32 bytes = sectors * DISK_SECTOR_BYTES;
    for (u32 at = 0; at < bytes;)
    {
        u32 take = bytes - at < INSTALL_CHECK_BLOCK_BYTES - check.in_block ? bytes - at
                                                                           : INSTALL_CHECK_BLOCK_BYTES - check.in_block;
        check.crc = crc_update(check.crc, read_back + at, take);
        at += take;
        check.in_block += take;
        if (check.in_block == INSTALL_CHECK_BLOCK_BYTES)
        {
            if (~check.crc != checksums[check.block])
            {
                *bad_block = check.block;
                return -EILSEQ;
            }

            check.block++;
            check.in_block = 0;
            check.crc = 0xFFFFFFFFu;
        }
    }

    check.done += sectors;
    check.read += bytes;
    u32 mb = (u32)(check.read / BYTES_PER_MB);
    if (mb / 16 != check.reported)
    {
        check.reported = mb / 16;
        char detail[48];
        report(STATUS_CHECKING, format_progress(detail, sizeof(detail), mb, " read back"), permille(mb));
    }

    return 0;
}

// The whole check at once, for INSTALL_END: minutes for a big game, each chunk progress for Loadout Bay's watchdog
// (upgrade.h).
static int check_copy(status_report report, u32 *bad_block)
{
    check_start();
    int status;
    while ((status = check_chunk(report, bad_block)) == 0)
    {
        upgrade_progress();
    }

    check.running = 0;
    return status > 0 ? 0 : status;
}

// After the PC's last byte: waits for what is still on its way, stops the
// writer, and sees that the whole game and its checksums arrived.
static int finish_data(status_report report)
{
    // The PC sends INSTALL_END (or INSTALL_FINISH) after its last byte, which may still be on its way.
    data_quiet = 0;
    while (client >= 0)
    {
        int waited = wire_wait(client, DATA_IDLE_SECONDS * 1000);
        if (waited <= 0)
        {
            data_quiet = waited == 0;
            break;
        }

        receive_some();
        report_progress(report);
    }

    close_client();
    report(STATUS_FINISHING, NULL, STATUS_NO_PROGRESS);
    int status = disk_stop();
    if (status == 0 && receive_error != 0)
    {
        status = receive_error;
    }

    if (status == 0 && (received_bytes < total_bytes || disk_written() < total_bytes
                        || checksum_bytes_received < checksum_count * 4))
    {
        status = -EPIPE;
    }

    return status;
}

// Ends the install: a game that got this far whole gets its header, which makes
// it a game OPL lists; any other is removed. Reports the result on the screen.
static int complete_install(int status, int skipped, status_report report, int *removed)
{
    *removed = 0;
    if (status == 0)
    {
        status = write_header_area(partition, header);
        if (status == 0)
        {
            fileXioIoctl2(partition, HIOCFLUSH, NULL, 0, NULL, 0);
        }
    }

    fileXioClose(partition);
    partition = -1;
    active = 0;
    last_whole = status == 0;
    // A game without its header is no use to anyone, so the disk never keeps one.
    if (status != 0)
    {
        *removed = remove_partition(partition_name) >= 0;
    }

    const char *detail = status == 0 && skipped ? "Not checked: the check was skipped."
                         : status == -ECANCELED ? "Cancelled in Loadout. It was removed."
                                                : NULL;
    report(status == 0 ? STATUS_INSTALLED : status == -EILSEQ ? STATUS_CHECK_FAILED : STATUS_INSTALL_FAILED, detail,
           STATUS_NO_PROGRESS);
    return status;
}

int install_last_whole(void)
{
    return last_whole;
}

int install_end(status_report report, u32 *bad_block, int *removed)
{
    *removed = 0;
    if (!active)
    {
        return -ENOENT;
    }

    if (check.running)
    {
        return -EBUSY;
    }

    int status = finish_data(report);
    if (status == 0 && checking)
    {
        status = check_copy(report, bad_block);
    }

    return complete_install(status, 0, report, removed);
}

int install_finish(status_report report, int *check_started, int *removed)
{
    *removed = 0;
    *check_started = 0;
    if (!active)
    {
        return -ENOENT;
    }

    if (check.running)
    {
        return -EBUSY;
    }

    int status = finish_data(report);
    if (status == 0 && checking)
    {
        check_start();
        check_result.known = 0;
        *check_started = 1;
        return 0;
    }

    return complete_install(status, 0, report, removed);
}

int install_data_quiet(void)
{
    int quiet = data_quiet;
    data_quiet = 0;
    return quiet;
}

int install_checking(void)
{
    return check.running;
}

static void end_check(int status, u32 bad_block, int skipped, status_report report)
{
    check.running = 0;
    check_result.read = check.read;
    check_result.bad_block = bad_block;
    check_result.skipped = skipped;
    check_result.status = complete_install(status, skipped, report, &check_result.removed);
    check_result.known = 1;
}

int install_check_step(status_report report)
{
    if (!check.running)
    {
        return 0;
    }

    for (int i = 0; i < CHECK_STEP_CHUNKS; i++)
    {
        u32 bad_block = 0;
        int status = check_chunk(report, &bad_block);
        if (status != 0)
        {
            end_check(status > 0 ? 0 : status, bad_block, 0, report);
            return 1;
        }
    }

    return 0;
}

int install_check_status(struct install_check *out)
{
    if (check.running)
    {
        out->total = total_bytes;
        out->checked = check.read;
        out->ended = 0;
        out->status = 0;
        out->bad_block = 0;
        out->removed = 0;
        out->skipped = 0;
        return 0;
    }

    if (!check_result.known)
    {
        return -ENOENT;
    }

    out->total = total_bytes;
    out->checked = check_result.read;
    out->ended = 1;
    out->status = check_result.status;
    out->bad_block = check_result.bad_block;
    out->removed = check_result.removed;
    out->skipped = check_result.skipped;
    return 0;
}

int install_check_stop(int keep, status_report report)
{
    if (!check.running)
    {
        // It ended before the request came: its status says how.
        return check_result.known ? 0 : -ENOENT;
    }

    end_check(keep ? 0 : -ECANCELED, 0, keep, report);
    return 0;
}

void install_check_finish(status_report report)
{
    while (install_check_step(report) == 0 && check.running)
    {
    }
}

int install_busy(void)
{
    return active;
}

void install_abort(void)
{
    if (active)
    {
        close_install();
        remove_partition(partition_name);
    }
}

int install_read_sectors(const char *name, u32 sub, u32 sector, u32 sectors, u8 *out)
{
    if (active)
    {
        return -EBUSY;
    }

    if (sectors == 0 || sectors > INSTALL_READ_MAX_SECTORS)
    {
        return -EINVAL;
    }

    // Only a game partition, found by name the way READ_ENTRY finds one, whether its header can be read or not.
    int status = games_there(name);
    if (status < 0)
    {
        return status;
    }

    char path[48];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return fd;
    }

    status = disk_read(fd, sub, sector, sectors, read_back);
    fileXioClose(fd);
    if (status == 0)
    {
        memcpy(out, read_back, sectors * DISK_SECTOR_BYTES);
    }

    return status;
}

int install_checksum_sectors(const char *name, u32 sub, u32 sector, u32 sectors, u32 chunk, u32 *crc)
{
    if (active)
    {
        return -EBUSY;
    }

    if (sectors == 0 || chunk == 0 || chunk > DISK_CHUNK_BYTES / DISK_SECTOR_BYTES)
    {
        return -EINVAL;
    }

    int status = games_there(name);
    if (status < 0)
    {
        return status;
    }

    char path[48];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return fd;
    }

    crc_init();
    u32 sum = 0xFFFFFFFFu;
    for (u32 done = 0; done < sectors && status >= 0;)
    {
        u32 step = sectors - done < chunk ? sectors - done : chunk;
        status = disk_read(fd, sub, sector + done, step, read_back);
        if (status >= 0)
        {
            sum = crc_update(sum, read_back, step * DISK_SECTOR_BYTES);
            // Each chunk read moves the count on: progress for Loadout Bay's watchdog (upgrade.h), as a part's sum can
            // take minutes.
            upgrade_progress();
        }

        done += step;
    }

    fileXioClose(fd);
    *crc = ~sum;
    return status < 0 ? status : 0;
}

// Only a game's name: PP.<disc ID>.HDL.<title> as Loadout Bay and HDLGameInstaller name
// games, or another tool's PP.<disc ID>.<rest>, such as PP.<disc ID>..<title>. The callers
// also check that the partition is a game partition and what its header holds.
static int is_game_name(const char *name)
{
    if (strncmp(name, "PP.", 3) != 0)
    {
        return 0;
    }

    const char *disc_id = name + 3;
    const char *end = strchr(disc_id, '.');
    if (end == NULL || end - disc_id > DISC_ID_MAX_LENGTH)
    {
        return 0;
    }

    char id[INSTALL_DISC_ID_BYTES];
    memset(id, 0, sizeof(id));
    memcpy(id, disc_id, (size_t)(end - disc_id));
    return valid_disc_id(id);
}

int install_remove_incomplete(const char *name)
{
    if (active && strcmp(name, partition_name) == 0)
    {
        return -EBUSY;
    }

    if (!is_game_name(name))
    {
        return -EPERM;
    }

    // The header is read again here, so a list read earlier cannot remove a game
    // that has been installed since.
    static u8 entry[GAMES_ENTRY_BYTES];
    int status = games_read(name, entry);
    if (status < 0)
    {
        return status;
    }

    for (int i = GAMES_NAME_BYTES; i < GAMES_ENTRY_BYTES; i++)
    {
        if (entry[i] != 0)
        {
            return -EPERM;
        }
    }

    return remove_partition(name);
}

int install_delete(const char *name)
{
    // Partitions are not removed while an install is writing to the disk.
    if (active)
    {
        return -EBUSY;
    }

    if (!is_game_name(name))
    {
        return -EPERM;
    }

    static u8 entry[GAMES_ENTRY_BYTES];
    int status = games_read(name, entry);
    if (status < 0)
    {
        return status;
    }

    // Only a whole game. An incomplete install has its own command, with its own check.
    if (wire_read_u32(entry + GAMES_NAME_BYTES) != HEADER_MAGIC)
    {
        return -EPERM;
    }

    return remove_partition(name);
}

int install_update(const char *name, const struct install_edit *edit, u8 *entry)
{
    if (active)
    {
        return -EBUSY;
    }

    if (!is_game_name(name))
    {
        return -EPERM;
    }

    size_t title_length = strnlen(edit->title, INSTALL_TITLE_BYTES);
    if (title_length == 0 || title_length == INSTALL_TITLE_BYTES)
    {
        return -EINVAL;
    }

    int status = games_read(name, entry);
    if (status < 0)
    {
        return status;
    }

    const u8 *current = entry + GAMES_NAME_BYTES;
    if (wire_read_u32(current) != HEADER_MAGIC)
    {
        return -EPERM;
    }

    u32 disc_type = wire_read_u32(current + HEADER_DISC_TYPE);
    if (edit->disc_type != disc_type && edit->disc_type != DISC_TYPE_CD && edit->disc_type != DISC_TYPE_CDDA
        && edit->disc_type != DISC_TYPE_DVD)
    {
        return -EINVAL;
    }

    // Every other byte stays as it is, including the HDL compatibility flags,
    // which HDLGameInstaller's update clears.
    memcpy(header, current, HEADER_BYTES);
    memset(header + HEADER_TITLE, 0, INSTALL_TITLE_BYTES);
    memcpy(header + HEADER_TITLE, edit->title, title_length);
    header[HEADER_COMPAT_FLAGS] = edit->compat_flags;
    header[HEADER_TRANSFER_TYPE] = edit->transfer_type;
    header[HEADER_TRANSFER_MODE] = edit->transfer_mode;
    wire_write_u32(header + HEADER_DISC_TYPE, edit->disc_type);

    char path[48];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    int fd = fileXioOpen(path, FIO_O_RDWR);
    if (fd < 0)
    {
        return fd;
    }

    status = write_header_area(fd, header);
    if (status == 0)
    {
        fileXioIoctl2(fd, HIOCFLUSH, NULL, 0, NULL, 0);
    }

    fileXioClose(fd);
    if (status < 0)
    {
        return status;
    }

    // The reply is the header as the disk now holds it.
    status = games_read(name, entry);
    if (status < 0)
    {
        return status;
    }

    return memcmp(entry + GAMES_NAME_BYTES, header, HEADER_BYTES) == 0 ? 0 : -EIO;
}
