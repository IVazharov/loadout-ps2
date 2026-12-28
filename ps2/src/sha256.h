// SHA-256 (FIPS 180-4), for telling known copies of a file on the console apart. Pure C, tested on the PC
// (`make -C ps2 test`).

#ifndef SHA256_H
#define SHA256_H

#include <stddef.h>
#include <stdint.h>

#define SHA256_BYTES 32

struct sha256
{
    uint32_t state[8];
    uint64_t length; // bytes added so far
    unsigned char block[64];
    size_t used; // bytes of block filled
};

void sha256_start(struct sha256 *sum);
void sha256_add(struct sha256 *sum, const void *data, size_t length);
void sha256_end(struct sha256 *sum, unsigned char digest[SHA256_BYTES]);

#endif
