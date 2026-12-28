// lwIP's sockets for tests on a PC: a peer that sends so many bytes, then stalls, comes back or closes, and that takes so many
// of a reply, on a clock of the tests' own. A call that would never return on the PS2 ends the case instead (HANG).

#ifndef LOADOUT_TEST_FAKE_LWIP_H
#define LOADOUT_TEST_FAKE_LWIP_H

#include <ps2ip.h>
#include <setjmp.h>
#include <string.h>

#define NET_SOCKETS 8
#define NET_NEVER (-1)
#define NET_SEND_LOW 23360 // lwIP's TCP_SNDLOWAT with ps2sdk's options, half of its send buffer

struct net_socket
{
    int open;
    int waiting;      // a listener: the socket its next accept gives, or 0
    int waiting_ms;   // and from when
    int length;       // the bytes the peer sends in all: byte i is (u8)(i * 7 + i / 251)
    int at;           // those received
    int stall_at;     // the peer sends this many, then nothing until resume_ms
    int resume_ms;    // NET_NEVER for a peer that is gone
    int drip_every;   // or, from stall_at on, drip_bytes more every so many milliseconds, 0 for never
    int drip_bytes;
    int late;         // the longest any of those had to wait to be received
    int closes;       // after its last byte: 1 its end, 2 a failure
    const unsigned char *content; // instead of the bytes above
    int zeros;        // zeros instead, for a big game, up to tail_at, where content goes on
    int tail_at;
    int fails;        // the connection failed: select tells it in the failed set alone
    int spurious;     // the times select says there is something to read when there isn't
    int refuses;      // before each send that is taken: the times lwIP has no memory for it, though there is room
    int refused;
    int datagram;     // a UDP socket: the size of each of its packets
    int takes;        // the most it takes of one send, 0 for all
    int full;         // a send wasn't taken whole: writable again only with NET_SEND_LOW free, as lwIP tells it
    const unsigned char *expected; // what is to be sent, compared byte by byte; wrong counts the bytes that differ
    int wrong;
    unsigned char *kept;           // where the first kept_size bytes sent go
    int kept_size;
    int room;         // the bytes of ours it takes before it stops, NET_NEVER for all
    int room_every;   // and so many milliseconds until it takes room_more more, 0 for never
    int room_more;
    int room_next;
    int sent;
};

static struct net_socket net[NET_SOCKETS];
static int net_ms;
static int net_select_fails; // so many selects end with an error
static jmp_buf net_hang;

static void net_reset(void)
{
    memset(net, 0, sizeof(net));
    net_ms = 0;
    net_select_fails = 0;
}

static struct net_socket *net_open(int fd, int length)
{
    memset(&net[fd], 0, sizeof(net[fd]));
    net[fd].open = 1;
    net[fd].length = length;
    net[fd].stall_at = length;
    net[fd].resume_ms = NET_NEVER;
    net[fd].room = NET_NEVER;
    return &net[fd];
}

static unsigned char net_byte(const struct net_socket *s, int i)
{
    return s->content != NULL ? s->content[i] : (unsigned char)(i * 7 + i / 251);
}

static int net_there(const struct net_socket *s)
{
    int stalled = s->stall_at < s->length && (s->resume_ms == NET_NEVER || net_ms < s->resume_ms);
    int come = stalled ? s->stall_at + (s->drip_every > 0 ? net_ms / s->drip_every * s->drip_bytes : 0) : s->length;
    return (come < s->length ? come : s->length) - s->at;
}

static int net_ended(const struct net_socket *s)
{
    return s->closes != 0 && s->at == s->length;
}

static void net_make_room(struct net_socket *s)
{
    while (s->room_every > 0 && net_ms >= s->room_next)
    {
        s->room += s->room_more;
        s->room_next += s->room_every;
    }
}

int lwip_recv(int fd, void *data, size_t length, int flags)
{
    struct net_socket *s = &net[fd];
    int there = net_there(s);
    if (there <= 0)
    {
        if (net_ended(s))
        {
            return s->closes == 1 ? 0 : -1;
        }

        if (flags & MSG_DONTWAIT)
        {
            return -1;
        }

        if (s->resume_ms == NET_NEVER || net_ms >= s->resume_ms)
        {
            longjmp(net_hang, 1);
        }

        net_ms = s->resume_ms;
        there = net_there(s);
    }

    int count = there < (int)length ? there : (int)length;
    int first = 0;
    if (s->zeros && s->at < s->tail_at)
    {
        first = s->tail_at - s->at < count ? s->tail_at - s->at : count;
        memset(data, 0, (size_t)first);
    }

    for (int i = first; i < count; i++)
    {
        ((unsigned char *)data)[i] = net_byte(s, s->at + i);
    }

    if (!(flags & MSG_PEEK))
    {
        if (s->drip_every > 0 && s->at >= s->stall_at)
        {
            int late = net_ms - ((s->at - s->stall_at) / s->drip_bytes + 1) * s->drip_every;
            s->late = late > s->late ? late : s->late;
        }

        s->at += count;
    }

    return count;
}

int lwip_send(int fd, const void *data, size_t length, int flags)
{
    struct net_socket *s = &net[fd];
    net_make_room(s);
    if (net_ended(s) || s->fails)
    {
        return -1;
    }

    if (s->refused < s->refuses)
    {
        s->refused++;
        return -1;
    }

    s->refused = 0;
    length = s->takes > 0 && (int)length > s->takes ? (size_t)s->takes : length;

    int count = s->room == NET_NEVER || s->room >= (int)length ? (int)length : s->room;
    if (count < (int)length && !(flags & MSG_DONTWAIT))
    {
        longjmp(net_hang, 1);
    }

    if (s->room != NET_NEVER)
    {
        s->room -= count;
    }

    s->full = count < (int)length;
    for (int i = 0; i < count; i++)
    {
        unsigned char byte = ((const unsigned char *)data)[i];
        s->wrong += s->expected != NULL && byte != s->expected[s->sent + i];
        if (s->sent + i < s->kept_size)
        {
            s->kept[s->sent + i] = byte;
        }
    }

    s->sent += count;
    return count > 0 ? count : -1;
}

static int net_ready(int count, const fd_set *readable, const fd_set *writable, const fd_set *failed, fd_set *got_read,
                     fd_set *got_write, fd_set *got_failed)
{
    int ready = 0;
    FD_ZERO(got_read);
    FD_ZERO(got_write);
    FD_ZERO(got_failed);
    for (int fd = 0; fd < count && fd < NET_SOCKETS; fd++)
    {
        struct net_socket *s = &net[fd];
        net_make_room(s);
        if (readable != NULL && FD_ISSET(fd, readable) && ((s->waiting != 0 && net_ms >= s->waiting_ms) || net_there(s) > 0 || net_ended(s)))
        {
            FD_SET(fd, got_read);
            ready++;
        }
        else if (readable != NULL && FD_ISSET(fd, readable) && s->spurious > 0)
        {
            s->spurious--;
            FD_SET(fd, got_read);
            ready++;
        }

        if (failed != NULL && FD_ISSET(fd, failed) && s->fails)
        {
            FD_SET(fd, got_failed);
            ready++;
        }

        if (writable != NULL && FD_ISSET(fd, writable) && (!s->full || s->room == NET_NEVER || s->room > NET_SEND_LOW))
        {
            FD_SET(fd, got_write);
            ready++;
        }
    }

    return ready;
}

int lwip_select(int count, fd_set *readable, fd_set *writable, fd_set *failed, struct timeval *wait)
{
    if (net_select_fails > 0)
    {
        net_select_fails--;
        return -1;
    }

    fd_set got_read, got_write, got_failed;
    int until = wait == NULL ? -1 : net_ms + (int)(wait->tv_sec * 1000 + wait->tv_usec / 1000);
    int ready;
    while ((ready = net_ready(count, readable, writable, failed, &got_read, &got_write, &got_failed)) == 0 && net_ms != until)
    {
        if (until < 0 && net_ms > 100000000)
        {
            longjmp(net_hang, 1);
        }

        // In steps of 10 ms, as a test's PC does nothing between them.
        net_ms = until >= 0 && until - net_ms < 10 ? until : net_ms + 10;
    }

    if (readable != NULL)
    {
        *readable = got_read;
    }

    if (writable != NULL)
    {
        *writable = got_write;
    }

    if (failed != NULL)
    {
        *failed = got_failed;
    }

    return ready;
}

int lwip_socket(int domain, int type, int protocol)
{
    (void)domain, (void)type, (void)protocol;
    for (int fd = 1; fd < NET_SOCKETS; fd++)
    {
        if (!net[fd].open)
        {
            net_open(fd, 0);
            return fd;
        }
    }

    return -1;
}

int lwip_bind(int fd, const struct sockaddr *address, socklen_t length)
{
    (void)fd, (void)address, (void)length;
    return 0;
}

int lwip_listen(int fd, int backlog)
{
    (void)fd, (void)backlog;
    return 0;
}

int lwip_accept(int fd, struct sockaddr *address, socklen_t *length)
{
    (void)address, (void)length;
    int client = net[fd].waiting;
    if (client == 0 || net_ms < net[fd].waiting_ms)
    {
        longjmp(net_hang, 1);
    }

    net[fd].waiting = 0;
    return client;
}

int lwip_setsockopt(int fd, int level, int name, const void *value, socklen_t length)
{
    (void)fd, (void)level, (void)name, (void)value, (void)length;
    return 0;
}

int lwip_close(int fd)
{
    net[fd].open = 0;
    return 0;
}

int lwip_recvfrom(int fd, void *data, size_t length, int flags, struct sockaddr *from, socklen_t *from_length)
{
    (void)from, (void)from_length;
    int packet = net[fd].datagram;
    return lwip_recv(fd, data, packet > 0 && packet < (int)length ? (size_t)packet : length, flags);
}

int lwip_sendto(int fd, const void *data, size_t length, int flags, const struct sockaddr *to, socklen_t to_length)
{
    (void)to, (void)to_length;
    return lwip_send(fd, data, length, flags);
}

#endif
