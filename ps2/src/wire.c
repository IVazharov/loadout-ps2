#include "wire.h"
#include "work.h"

#include <ps2ip.h>
#include <string.h>
#include <timer.h>

// A wait is made of short ones, so that leaving the PS2 (work.h) ends it soon.
#define WAIT_STEP_MS 250
// Between two tries of a send that lwIP has no memory for, though the socket has room.
#define SEND_RETRY_MS 10

u32 wire_read_u32(const u8 *bytes)
{
    return (u32)bytes[0] | (u32)bytes[1] << 8 | (u32)bytes[2] << 16 | (u32)bytes[3] << 24;
}

u64 wire_read_u64(const u8 *bytes)
{
    return (u64)wire_read_u32(bytes) | (u64)wire_read_u32(bytes + 4) << 32;
}

void wire_write_u32(u8 *bytes, u32 value)
{
    for (int i = 0; i < 4; i++)
    {
        bytes[i] = (u8)(value >> (8 * i));
    }
}

void wire_write_u64(u8 *bytes, u64 value)
{
    wire_write_u32(bytes, (u32)value);
    wire_write_u32(bytes + 4, (u32)(value >> 32));
}

// Waits until the socket can be read, or written: 1, 0 when it couldn't within the milliseconds, -1 as wire_wait.
static int wait_ready(int fd, int milliseconds, int writing)
{
    for (int waited = 0;;)
    {
        int step = milliseconds - waited < WAIT_STEP_MS ? milliseconds - waited : WAIT_STEP_MS;
        fd_set ready;
        fd_set failed;
        FD_ZERO(&ready);
        FD_ZERO(&failed);
        FD_SET(fd, &ready);
        FD_SET(fd, &failed);
        struct timeval wait = {step / 1000, step % 1000 * 1000};
        int count = lwip_select(fd + 1, writing ? NULL : &ready, writing ? &ready : NULL, &failed, &wait);
        if (count != 0)
        {
            return count < 0 ? -1 : 1;
        }

        waited += step;
        if (work_leaving())
        {
            return -1;
        }

        if (waited >= milliseconds)
        {
            return 0;
        }
    }
}

int wire_wait(int fd, int milliseconds)
{
    return wait_ready(fd, milliseconds, 0);
}

int wire_receive_some(int fd, u8 *data, int length, int milliseconds)
{
    // What has arrived is taken without a wait, so a stream that keeps up costs one call a time.
    int count = lwip_recv(fd, data, length, MSG_DONTWAIT);
    if (count < 0)
    {
        // Nothing there, or the connection failed, which the wait tells too.
        int ready = wait_ready(fd, milliseconds, 0);
        if (ready <= 0)
        {
            return ready;
        }

        count = lwip_recv(fd, data, length, MSG_DONTWAIT);
    }

    return count > 0 ? count : -1;
}

int wire_receive_exactly(int fd, u8 *data, int length)
{
    int done = 0;
    while (done < length)
    {
        int count = wire_receive_some(fd, data + done, length - done, WIRE_QUIET_SECONDS * 1000);
        if (count <= 0)
        {
            return -1;
        }

        done += count;
    }

    return 0;
}

int wire_receive_within(int fd, u8 *data, int length, int seconds)
{
    u64 started = GetTimerSystemTime();
    int done = 0;
    while (done < length)
    {
        int waited = (int)((GetTimerSystemTime() - started) / (kBUSCLK / 1000u));
        int count = waited < seconds * 1000 ? wire_receive_some(fd, data + done, length - done, seconds * 1000 - waited) : 0;
        if (count <= 0)
        {
            return -1;
        }

        done += count;
    }

    return 0;
}

int wire_peer_gone(int fd)
{
    fd_set readable;
    fd_set failed;
    FD_ZERO(&readable);
    FD_ZERO(&failed);
    FD_SET(fd, &readable);
    FD_SET(fd, &failed);
    struct timeval now = {0, 0};
    int ready = lwip_select(fd + 1, &readable, NULL, &failed, &now);
    if (ready < 0)
    {
        return 1;
    }

    if (FD_ISSET(fd, &failed))
    {
        return 1;
    }

    if (!FD_ISSET(fd, &readable))
    {
        return 0;
    }

    // Readable: its end (0 bytes), an error (a reset), or bytes it sent, which stay where they are.
    u8 byte;
    return lwip_recv(fd, &byte, 1, MSG_PEEK | MSG_DONTWAIT) <= 0;
}

int wire_send_all(int fd, const u8 *data, int length)
{
    int done = 0;
    int refused = 0;
    while (done < length)
    {
        // lwIP takes a send's length as 16 bits: 64 KiB in one call never goes out. It takes what its buffer has room for, and
        // more once the PC has acknowledged some: a PC that is gone never does.
        int step = length - done < WIRE_SEND_CHUNK ? length - done : WIRE_SEND_CHUNK;
        int count = lwip_send(fd, data + done, step, MSG_DONTWAIT);
        if (count > 0)
        {
            done += count;
            refused = 0;
            continue;
        }

        if (wire_peer_gone(fd) || wait_ready(fd, WIRE_QUIET_SECONDS * 1000, 1) <= 0)
        {
            return -1;
        }

        // Room, yet nothing taken: lwIP is short of memory, for a moment.
        if (refused > 0)
        {
            struct timeval pause = {0, SEND_RETRY_MS * 1000};
            lwip_select(0, NULL, NULL, NULL, &pause);
        }

        if (++refused > WIRE_QUIET_SECONDS * 1000 / SEND_RETRY_MS)
        {
            return -1;
        }
    }

    return 0;
}

int wire_open_socket(int type, int port)
{
    int fd = lwip_socket(AF_INET, type, 0);
    if (fd < 0)
    {
        return -1;
    }

    struct sockaddr_in address;
    memset(&address, 0, sizeof(address));
    address.sin_family = AF_INET;
    address.sin_port = htons(port);
    address.sin_addr.s_addr = htonl(INADDR_ANY);
    if (lwip_bind(fd, (struct sockaddr *)&address, sizeof(address)) < 0
        || (type == SOCK_STREAM && lwip_listen(fd, 1) < 0))
    {
        lwip_close(fd);
        return -1;
    }

    return fd;
}
