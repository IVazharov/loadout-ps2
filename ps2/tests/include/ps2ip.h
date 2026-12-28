// Stands in for ps2sdk's ps2ip.h when the tests build Loadout Bay's code on a PC: lwIP's IPv4 address type with the macro
// that fills one (config.c), and its sockets (wire.c, install.c, bench.c), which fake_lwip.h plays.

#ifndef LOADOUT_TEST_PS2IP_H
#define LOADOUT_TEST_PS2IP_H

#include <netinet/in.h>
#include <netinet/tcp.h>
#include <stdint.h>
#include <sys/select.h>
#include <sys/socket.h>
#include <sys/time.h>

struct ip4_addr
{
    uint32_t addr;
};

#define IP4_ADDR(address, a, b, c, d) \
    ((address)->addr = ((uint32_t)(a) << 24) | ((uint32_t)(b) << 16) | ((uint32_t)(c) << 8) | (uint32_t)(d))

int lwip_socket(int domain, int type, int protocol);
int lwip_bind(int fd, const struct sockaddr *address, socklen_t length);
int lwip_listen(int fd, int backlog);
int lwip_accept(int fd, struct sockaddr *address, socklen_t *length);
int lwip_recv(int fd, void *data, size_t length, int flags);
int lwip_recvfrom(int fd, void *data, size_t length, int flags, struct sockaddr *from, socklen_t *from_length);
int lwip_send(int fd, const void *data, size_t length, int flags);
int lwip_sendto(int fd, const void *data, size_t length, int flags, const struct sockaddr *to, socklen_t to_length);
int lwip_select(int count, fd_set *readable, fd_set *writable, fd_set *failed, struct timeval *wait);
int lwip_setsockopt(int fd, int level, int name, const void *value, socklen_t length);
int lwip_close(int fd);

#endif
