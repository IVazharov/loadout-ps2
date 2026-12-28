// Tests of layout.c's write pieces built for the PC: `make -C ps2 test`.

#include "layout.h"

#include <stdio.h>

static int failures;

static void expect(unsigned bytes_left, unsigned unit, unsigned sectors_left, unsigned expected)
{
    unsigned got = layout_write_piece(bytes_left, unit, sectors_left);
    if (got != expected)
    {
        printf("FAIL a piece of %u, unit %u, %u sectors left: %u, expected %u\n", bytes_left, unit, sectors_left, got, expected);
        failures++;
    }
}

int main(void)
{
    expect(262144, 262144, 1000000, 262144);
    expect(262144, 65536, 1000000, 65536);
    expect(4096, 65536, 1000000, 4096);
    expect(262144, 262144, 3, 1536);
    // 4 GiB, 8 GiB, and just past them: in 32 bits these wrap to 0 or next to nothing, and the write never ended.
    expect(262144, 262144, 8388608, 262144);
    expect(262144, 262144, 8388609, 262144);
    expect(262144, 262144, 16777216, 262144);
    printf("layout: %d failure(s)\n", failures);
    return failures != 0;
}
