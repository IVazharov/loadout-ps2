// Little-endian numbers and TCP/UDP sockets shared by the speed test and the
// control protocol.

#ifndef LOADOUT_WIRE_H
#define LOADOUT_WIRE_H

#include <tamtypes.h>

u32 wire_read_u32(const u8 *bytes);
u64 wire_read_u64(const u8 *bytes);
void wire_write_u32(u8 *bytes, u32 value);
void wire_write_u64(u8 *bytes, u64 value);

// How long a PC may say nothing in the middle of a request or a speed test, or take nothing of a reply, before it counts as
// gone: one that lost its power or its network sends no end of the connection. The same 30 seconds a connection may stay
// idle between requests (docs/bay-protocol.md). Each byte that comes starts the time anew, so a slow PC is never cut off:
// Loadout has a request whole before it sends it. Of a reply longer than lwIP's send buffer (46,720 bytes) the PC must take
// about 23 KB in that time: lwIP tells of room only once more than half of the buffer is free.
#define WIRE_QUIET_SECONDS 30

// Waits until the socket has something to read (its end and a failure too). Returns 1, 0 when nothing came within the
// milliseconds, or -1 when the wait failed or the PS2 is being left (work.h).
int wire_wait(int fd, int milliseconds);

// Receives what is there, up to length bytes, waiting at most so many milliseconds for the first. Returns the byte count, 0
// when nothing came in that time, or -1 when the connection ended or failed, or the PS2 is being left while nothing comes.
int wire_receive_some(int fd, u8 *data, int length, int milliseconds);

// Receives exactly length bytes. Returns 0, or -1 if the connection ended first or was quiet for WIRE_QUIET_SECONDS.
int wire_receive_exactly(int fd, u8 *data, int length);

// As wire_receive_exactly, but all of it must be here within so many seconds, however slowly it comes: for the requests that
// come while Loadout Bay has other work to go on with (opljob.h).
int wire_receive_within(int fd, u8 *data, int length, int seconds);

// Whether the peer has closed the connection (or it failed), looked at without waiting and without taking anything it
// sent: 1 or 0. A request the peer sent meanwhile is left for wire_receive_exactly.
int wire_peer_gone(int fd);

// Sends all length bytes, at most WIRE_SEND_CHUNK per lwip_send. Returns 0, or
// -1 if the connection failed, or took no byte for WIRE_QUIET_SECONDS.
#define WIRE_SEND_CHUNK (16 * 1024)
int wire_send_all(int fd, const u8 *data, int length);

// Opens a socket bound to port on every address; a TCP socket also listens.
// Returns the socket, or -1.
int wire_open_socket(int type, int port);

#endif
