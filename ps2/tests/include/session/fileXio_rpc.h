// Stands in for ps2sdk's fileXio_rpc.h when the tests build install.c on a PC: the calls it makes, which the test plays.
// In a folder of its own: mount_test.c takes ps2sdk's.

#ifndef LOADOUT_TEST_FILEXIO_RPC_H
#define LOADOUT_TEST_FILEXIO_RPC_H

int fileXioOpen(const char *path, int flags, ...);
int fileXioClose(int fd);
int fileXioWrite(int fd, const void *data, int length);
int fileXioLseek(int fd, long offset, int from);
int fileXioRemove(const char *path);
int fileXioDevctl(const char *name, int command, void *in, unsigned int in_length, void *out, unsigned int out_length);
int fileXioIoctl2(int fd, int command, void *in, unsigned int in_length, void *out, unsigned int out_length);

#endif
