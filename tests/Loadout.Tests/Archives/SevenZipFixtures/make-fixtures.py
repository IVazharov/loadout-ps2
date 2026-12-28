"""Makes the 7z fixtures for SevenZipArchiveTests (run with: python -I make-fixtures.py).

No 7-Zip is needed: the data is packed by Python's lzma module (liblzma, the same LZMA and LZMA2 as 7-Zip) and the
archive is laid out after 7-Zip's 7zFormat.txt. The files and their contents are the ones the tests expect:
  neutrino/                 a folder
  neutrino/modules/         a folder
  neutrino/neutrino.elf     150,000 bytes from a fixed LCG (incompressible, so LZMA2 stores it as is)
  neutrino/modules/a.irx    text lines "line <n>: Loadout unpacks Neutrino.\n" cut to 120,000 bytes (packed as LZMA)
  neutrino/version.txt      "v9.9.9\n"
  neutrino/empty.txt        no bytes
Archives:
  files.7z           one LZMA2 block, header as it is
  packed-header.7z   one LZMA2 block, header packed with LZMA (as 7-Zip writes it)
  bcj.7z             the two .txt files stored under the BCJ x86 filter's coder id, which Loadout does not unpack
  neutrino.7z        laid out as Neutrino's release (files at the root, a udpfs_server folder, version.txt
                     "v1.8.0-35-g7b6e14b"), for NhddlTests
"""
import lzma
import struct
import zlib
from pathlib import Path


def lcg_bytes(count):
    x, out = 1, bytearray()
    for _ in range(count):
        x = (x * 1103515245 + 12345) & 0x7FFFFFFF
        out.append((x >> 16) & 0xFF)
    return bytes(out)


def text_bytes(count):
    out, n = bytearray(), 0
    while len(out) < count:
        out += f"line {n}: Loadout unpacks Neutrino.\n".encode("ascii")
        n += 1
    return bytes(out[:count])


FILES = [
    ("neutrino", None),
    ("neutrino/modules", None),
    ("neutrino/neutrino.elf", lcg_bytes(150_000)),
    ("neutrino/modules/a.irx", text_bytes(120_000)),
    ("neutrino/version.txt", b"v9.9.9\n"),
    ("neutrino/empty.txt", b""),
]


def number(v):
    for n in range(8):
        if v < 1 << (8 * n + 7 - n):
            first = ((0xFF << (8 - n)) & 0xFF) | (v >> (8 * n))
            return bytes([first]) + (v & ((1 << (8 * n)) - 1)).to_bytes(n, "little")
    return b"\xff" + v.to_bytes(8, "little")


def bits(values):
    out, byte, mask = bytearray(), 0, 0x80
    for v in values:
        if v:
            byte |= mask
        mask >>= 1
        if mask == 0:
            out.append(byte)
            byte, mask = 0, 0x80
    if mask != 0x80:
        out.append(byte)
    return bytes(out)


def crc(data):
    return zlib.crc32(data) & 0xFFFFFFFF


def lzma2(data):
    return lzma.compress(data, format=lzma.FORMAT_RAW, filters=[{"id": lzma.FILTER_LZMA2, "preset": 6}])


def lzma1(data):
    props = {"id": lzma.FILTER_LZMA1, "dict_size": 1 << 16, "lc": 3, "lp": 0, "pb": 2}
    packed = lzma.compress(data, format=lzma.FORMAT_RAW, filters=[props])
    return packed, bytes([3 + 0 * 9 + 2 * 45]) + (1 << 16).to_bytes(4, "little")


def folder(coder_id, props):
    flags = len(coder_id) | (0x20 if props is not None else 0)
    out = number(1) + bytes([flags]) + coder_id
    if props is not None:
        out += number(len(props)) + props
    return out


def streams_info(pack_pos, packed_size, coder, unpack_size, sub_sizes=None, sub_crcs=None, folder_crc=None):
    out = b"\x06" + number(pack_pos) + number(1) + b"\x09" + number(packed_size) + b"\x00"
    out += b"\x07\x0b" + number(1) + b"\x00" + coder + b"\x0c" + number(unpack_size)
    if folder_crc is not None:
        out += b"\x0a\x01" + struct.pack("<I", folder_crc)
    out += b"\x00"
    if sub_sizes is not None:
        out += b"\x08\x0d" + number(len(sub_sizes))
        if len(sub_sizes) > 1:
            out += b"\x09" + b"".join(number(s) for s in sub_sizes[:-1])
        out += b"\x0a\x01" + b"".join(struct.pack("<I", c) for c in sub_crcs) + b"\x00"
    return out + b"\x00"


def files_info(files):
    names = b"".join(name.encode("utf-16-le") + b"\x00\x00" for name, _ in files)
    empty_stream = [data is None or len(data) == 0 for _, data in files]
    empty_file = [data is not None for (_, data), empty in zip(files, empty_stream) if empty]
    out = b"\x05" + number(len(files))
    out += b"\x0e" + number(len(bits(empty_stream))) + bits(empty_stream)
    out += b"\x0f" + number(len(bits(empty_file))) + bits(empty_file)
    name_data = b"\x00" + names
    out += b"\x11" + number(len(name_data)) + name_data
    return out + b"\x00"


def archive(packed_streams, header):
    body = b"".join(packed_streams)
    start = struct.pack("<QQI", len(body), len(header), crc(header))
    return b"7z\xbc\xaf\x27\x1c\x00\x04" + struct.pack("<I", crc(start)) + start + body + header


def make(coder_id, props, packer, packed_header, files=FILES):
    contents = [data for _, data in files if data]
    unpacked = b"".join(contents)
    packed = packer(unpacked)
    sizes = [len(d) for d in contents]
    header = b"\x01\x04" + streams_info(0, len(packed), folder(coder_id, props), len(unpacked), sizes, [crc(d) for d in contents])
    header += files_info(files) + b"\x00"
    if not packed_header:
        return archive([packed], header)
    packed_head, head_props = lzma1(header)
    encoded = b"\x17" + streams_info(len(packed), len(packed_head), folder(b"\x03\x01\x01", head_props), len(header), folder_crc=crc(header))
    return archive([packed, packed_head], encoded)


here = Path(__file__).parent
(here / "files.7z").write_bytes(make(b"\x21", bytes([22]), lzma2, False))
(here / "packed-header.7z").write_bytes(make(b"\x21", bytes([22]), lzma2, True))
(here / "bcj.7z").write_bytes(make(b"\x03\x03\x01\x03", None, lambda d: d, False, [f for f in FILES if f[0].endswith(".txt")]))
NEUTRINO = [
    ("modules", None),
    ("udpfs_server", None),
    ("neutrino.elf", lcg_bytes(5_000)),
    ("modules/x.irx", text_bytes(3_000)),
    ("udpfs_server/udpfs_server.py", b"print('server')\n"),
    ("version.txt", b"v1.8.0-35-g7b6e14b\n"),
]
(here / "neutrino.7z").write_bytes(make(b"\x21", bytes([22]), lzma2, True, NEUTRINO))
for name in ("files.7z", "packed-header.7z", "bcj.7z", "neutrino.7z"):
    print(name, (here / name).stat().st_size)
