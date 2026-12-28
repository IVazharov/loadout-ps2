// The IOP's flags of an open, as ps2sdk's sys/fcntl.h has them, in place of the PC's, for the tests of the USB stick's driver: it
// asks for O_RDONLY as a bit, which the PC's hasn't.

#ifndef LOADOUT_TEST_IOP_FCNTL_H
#define LOADOUT_TEST_IOP_FCNTL_H

#include <fcntl.h>

#undef O_RDONLY
#undef O_WRONLY
#undef O_RDWR
#undef O_APPEND
#undef O_CREAT
#undef O_TRUNC
#define O_RDONLY 0x0001
#define O_WRONLY 0x0002
#define O_RDWR 0x0003
#define O_APPEND 0x0100
#define O_CREAT 0x0200
#define O_TRUNC 0x0400

#endif
