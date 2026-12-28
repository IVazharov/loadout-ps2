// Stands in for ps2sdk's tamtypes.h when the tests build paths.c on a PC:
// paths.h uses only its fixed-size integer types.

#ifndef LOADOUT_TEST_TAMTYPES_H
#define LOADOUT_TEST_TAMTYPES_H

#include <stdint.h>

typedef uint8_t u8;
typedef uint16_t u16;
typedef uint32_t u32;
typedef uint64_t u64;
typedef int8_t s8;
typedef int16_t s16;
typedef int32_t s32;
typedef int64_t s64;

#endif
