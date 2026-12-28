// Tests of wire.c built for the PC: `make -C ps2 test`. A PC that vanishes, pauses or closes at every byte of a request or a
// reply (fake_lwip.h), and one too slow to be taken for gone.

#include "wire.h"
#include "work.h"

#include "fake_lwip.h"

#include <stdio.h>
#include <timer.h>

#define PC 3
#define LENGTH 700

static int failures;
static u8 buffer[80 * 1024];

#define EXPECT(condition, ...)              \
    do                                      \
    {                                       \
        if (!(condition))                   \
        {                                   \
            printf("FAIL " __VA_ARGS__);    \
            printf(" (at %d ms)\n", net_ms); \
            failures++;                     \
        }                                   \
    } while (0)

static int receive(int length)
{
    memset(buffer, 0xEE, sizeof(buffer));
    return setjmp(net_hang) != 0 ? -99 : wire_receive_exactly(PC, buffer, length);
}

static int whole(int length)
{
    for (int i = 0; i < length; i++)
    {
        if (buffer[i] != net_byte(&net[PC], i))
        {
            return 0;
        }
    }

    return 1;
}

static void receives(void)
{
    for (int at = 0; at < LENGTH; at++)
    {
        // Gone after at bytes, with no end of the connection.
        net_reset();
        net_open(PC, LENGTH)->stall_at = at;
        int got = receive(LENGTH);
        EXPECT(got == -1 && net_ms >= 30000 && net_ms <= 31000, "gone after %d bytes: %d", at, got);

        // Quiet for 29 seconds, then on.
        net_reset();
        struct net_socket *pc = net_open(PC, LENGTH);
        pc->stall_at = at;
        pc->resume_ms = 29000;
        got = receive(LENGTH);
        EXPECT(got == 0 && whole(LENGTH), "a pause after %d bytes: %d", at, got);

        // Closed, and failed: told at once.
        for (int closes = 1; closes <= 2; closes++)
        {
            net_reset();
            net_open(PC, at)->closes = closes;
            got = receive(LENGTH);
            EXPECT(got == -1 && net_ms < 1000, "closed (%d) after %d bytes: %d", closes, at, got);
        }
    }

    // What the receive leaves is the next request's.
    net_reset();
    net_open(PC, LENGTH + 5);
    EXPECT(receive(LENGTH) == 0 && net[PC].at == LENGTH, "the next request's bytes were taken: %d", net[PC].at);
}

static void receives_some(void)
{
    net_reset();
    struct net_socket *pc = net_open(PC, 100);
    pc->stall_at = 40;
    pc->resume_ms = 5000;
    EXPECT(wire_receive_some(PC, buffer, 100, 1000) == 40 && net_ms == 0, "what is there wasn't given at once");
    EXPECT(wire_receive_some(PC, buffer, 100, 1000) == 0 && net_ms == 1000, "a pause isn't 0 after its second");
    EXPECT(wire_receive_some(PC, buffer, 100, 0) == 0 && net_ms == 1000, "no wait asked, but it waited");
    EXPECT(wire_receive_some(PC, buffer, 100, 9000) == 60 && net_ms == 5000, "its next bytes weren't given as they came");
    EXPECT(wire_wait(PC, 700) == 0 && net_ms == 5700, "a wait of 700 ms");

    // A select that fails is no byte to read.
    net_reset();
    net_open(PC, 100)->stall_at = 0;
    net_select_fails = 2;
    EXPECT(wire_wait(PC, 700) == -1 && receive(100) == -1, "a select that fails");

    // Told that there is something, though there isn't: never a receive without a limit.
    net_reset();
    pc = net_open(PC, 100);
    pc->stall_at = 0;
    pc->spurious = 1;
    EXPECT(receive(100) == -1, "a select that was wrong ends in a wait without end");
}

static int send_reply(int length)
{
    return setjmp(net_hang) != 0 ? -99 : wire_send_all(PC, buffer, length);
}

static void sends(void)
{
    for (int i = 0; i < 65548; i++)
    {
        buffer[i] = (u8)(i * 11 + i / 253);
    }

    static const int rooms[] = {0, 1, 2, 11, 12, 13, 1459, 1460, 16383, 16384, 16385, 46720, 65535, 65547};
    for (unsigned i = 0; i < sizeof(rooms) / sizeof(rooms[0]); i++)
    {
        // Gone: it acknowledges no more than so many bytes.
        net_reset();
        net_open(PC, 0)->room = rooms[i];
        int got = send_reply(65548);
        EXPECT(got == -1 && net_ms >= 30000 && net_ms <= 31000, "a reply cut after %d bytes: %d", rooms[i], got);

        // Slow, but 23 KB in under 30 seconds: 1,460 more bytes every 1.7 seconds. Each byte is the reply's own.
        net_reset();
        struct net_socket *pc = net_open(PC, 0);
        pc->room = rooms[i];
        pc->room_every = pc->room_next = 1700;
        pc->room_more = 1460;
        pc->expected = buffer;
        got = send_reply(65548);
        EXPECT(got == 0 && pc->sent == 65548 && pc->wrong == 0, "a slow reply from %d bytes: %d, %d sent, %d wrong", rooms[i], got,
               pc->sent, pc->wrong);

        // Closed while it waits for more.
        net_reset();
        pc = net_open(PC, 0);
        pc->room = rooms[i];
        pc->closes = 1;
        got = send_reply(65548);
        EXPECT(got == -1 && net_ms < 1000, "a reply to a closed connection from %d bytes: %d", rooms[i], got);
    }

    // The connection failed, which only select's third set tells: at once, not after 30 seconds.
    net_reset();
    net_open(PC, 0)->fails = 1;
    EXPECT(send_reply(100) == -1 && net_ms < 1000, "a failed connection is taken for a slow one");

    // lwIP is out of memory for a second: the send waits for it, and goes on.
    net_reset();
    struct net_socket *poor = net_open(PC, 0);
    poor->refuses = 101;
    poor->expected = buffer;
    EXPECT(send_reply(100) == 0 && poor->wrong == 0 && net_ms >= 900 && net_ms <= 2000, "no pause while lwIP has no memory");

    // For good: given up.
    net_reset();
    net_open(PC, 0)->refuses = 1000000;
    EXPECT(send_reply(100) == -1 && net_ms >= 25000 && net_ms <= 45000, "a send refused for good");

    // Twice before each of 4,097 small pieces: they never add up to a connection given up.
    net_reset();
    poor = net_open(PC, 0);
    poor->refuses = 2;
    poor->takes = 16;
    poor->expected = buffer;
    EXPECT(send_reply(65548) == 0 && poor->sent == 65548 && poor->wrong == 0, "refusals add up: %d sent", poor->sent);

    // A request the PC sent meanwhile is no end of the connection.
    net_reset();
    struct net_socket *pc = net_open(PC, 12);
    pc->room = 100;
    pc->room_every = pc->room_next = 1000;
    pc->room_more = 30000;
    EXPECT(send_reply(5000) == 0 && pc->at == 0, "a waiting request ended the reply");
}

// Last, as there is no way back from it.
static void leaves(void)
{
    work_leave();
    net_reset();
    net_open(PC, LENGTH)->stall_at = 5;
    int got = receive(LENGTH);
    EXPECT(got == -1 && net_ms <= 500, "leaving waits for a PC that is gone: %d", got);
    net_reset();
    net_open(PC, 0)->room = 5;
    got = send_reply(100);
    EXPECT(got == -1 && net_ms <= 500, "leaving waits for a reply to be taken: %d", got);
    net_reset();
    net_open(PC, LENGTH);
    EXPECT(receive(LENGTH) == 0, "a request that is there isn't taken whole");
}

u64 GetTimerSystemTime(void)
{
    return (u64)net_ms * (kBUSCLK / 1000u);
}

static int receive_within(int length, int seconds)
{
    memset(buffer, 0xEE, sizeof(buffer));
    return setjmp(net_hang) != 0 ? -99 : wire_receive_within(PC, buffer, length, seconds);
}

// All of it within the time, or the PC is given up, wherever it stopped and however slowly it goes on.
static void receives_within(void)
{
    net_reset();
    net_open(PC, LENGTH);
    EXPECT(receive_within(LENGTH, 10) == 0 && whole(LENGTH), "whole at once");
    for (int at = 0; at < LENGTH; at++)
    {
        net_reset();
        net_open(PC, LENGTH)->stall_at = at;
        int got = receive_within(LENGTH, 10);
        EXPECT(got == -1 && net_ms >= 10000 && net_ms <= 10500, "gone after %d bytes: %d", at, got);

        net_reset();
        struct net_socket *pc = net_open(PC, LENGTH);
        pc->stall_at = at;
        pc->resume_ms = 9000;
        got = receive_within(LENGTH, 10);
        EXPECT(got == 0 && whole(LENGTH), "a pause of 9 seconds after %d bytes: %d", at, got);
    }

    // A byte a second would hold up what else there is to do for 700 seconds.
    net_reset();
    struct net_socket *pc = net_open(PC, LENGTH);
    pc->stall_at = 0;
    pc->drip_every = 1000;
    pc->drip_bytes = 1;
    int got = receive_within(LENGTH, 10);
    EXPECT(got == -1 && net_ms <= 10500, "a trickle: %d", got);
}

int main(void)
{
    receives();
    receives_within();
    receives_some();
    sends();
    leaves();
    printf("wire: %d failure(s)\n", failures);
    return failures != 0;
}
