"""Makes the ZSO test fixtures with the reference LZ4 library, so Loadout's own decoder is checked against it.

    python -I make-fixtures.py <path to OPL's pc/ziso.py>

Needs the lz4 package (pip install lz4: the reference LZ4 library's bindings). Writes, next to this script:
  image.bin       64 sectors of test data: zeros, text, counters, short repeats, long runs, and noise that doesn't
                  compress (so a ZSO keeps it as it is)
  lz4-blocks.bin  each sector encoded by the reference library as one LZ4 block, in its fast mode and its HC mode at
                  level 9 (as OPL's ziso.py uses it): records of a 2-byte little-endian length and the block
  opl-ziso.zso    image.bin as OPL's ziso.py packs it (-c 9)
"""
import os
import struct
import subprocess
import sys

import lz4.block

SECTOR = 2048
HERE = os.path.dirname(os.path.abspath(__file__))


def noise(seed, count):
    """Bytes from a fixed linear congruential generator, the same everywhere."""
    out = bytearray()
    state = seed
    for _ in range(count):
        state = (state * 1103515245 + 12345) & 0x7FFFFFFF
        out.append((state >> 16) & 0xFF)
    return bytes(out)


def sector(kind, n):
    if kind == "zeros":
        return bytes(SECTOR)
    if kind == "text":
        line = ("BOOT2 = cdrom0:\\SLUS_208.18;1\r\nVER = 1.00\r\nVMODE = NTSC\r\n%d " % n).encode()
        return (line * (SECTOR // len(line) + 1))[:SECTOR]
    if kind == "counter":
        return b"".join(struct.pack("<I", n * 1000 + i) for i in range(SECTOR // 4))
    if kind == "repeat":
        return (bytes([n & 0xFF, 0x41, 0x42]) * SECTOR)[:SECTOR]
    if kind == "run":
        return bytes([0x20]) * 700 + noise(n, 48) + bytes([0xFF]) * (SECTOR - 748)
    if kind == "noise":
        return noise(n + 7, SECTOR)
    if kind == "mixed":
        return noise(n, 300) + bytes(400) + noise(n, 300) + b"PLAYSTATION" * 50 + noise(n + 1, SECTOR - 1550)
    raise ValueError(kind)


def main():
    if len(sys.argv) != 2:
        print(__doc__)
        return 2

    kinds = ["zeros", "text", "counter", "repeat", "run", "noise", "mixed"]
    image = b"".join(sector(kinds[n % len(kinds)], n) for n in range(64))
    with open(os.path.join(HERE, "image.bin"), "wb") as f:
        f.write(image)

    with open(os.path.join(HERE, "lz4-blocks.bin"), "wb") as f:
        for n in range(64):
            plain = image[n * SECTOR:(n + 1) * SECTOR]
            for mode, level in (("default", 0), ("high_compression", 9)):
                block = lz4.block.compress(plain, mode=mode, compression=level, store_size=False)
                assert lz4.block.decompress(block, uncompressed_size=SECTOR) == plain
                f.write(struct.pack("<H", len(block)) + block)

    subprocess.run([sys.executable, "-I", sys.argv[1], "-c", "9", os.path.join(HERE, "image.bin"), os.path.join(HERE, "opl-ziso.zso")], check=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
