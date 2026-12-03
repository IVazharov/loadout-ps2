"""Makes the OPL ELF fixtures for OplElfTests (run with: python -I make-fixtures.py, in this folder).

No real OPL file is used, and none may be committed: a packed OPL carries ps2-packer's stub (GPL-2.0) and OPL is
AFL-3.0, while Loadout is MIT. Each fixture is a few hundred bytes laid out as ps2-packer lays out a packed ELF
(https://github.com/ps2dev/ps2-packer: ps2-packer.c, lzma-packer.c, stub/crt0.s, stub/main.c, stub/packer-stub.h):
one PT_LOAD at file offset 0x60 holding the packed header { entryAddr; numSections }, each section's header
{ originalSize; zeroByteSize; virtualAddr; compressedSize } with its 5 LZMA property bytes and its LZMA stream (with
its end mark, no size field), the next header at the next 4-byte boundary, and then the stub at 0x01D00000, whose
words are the signature ("LZMA") and PackedELF (the data's address), then 5 nops, then the entry. The data is packed
by Python's lzma module (liblzma: FORMAT_ALONE, level 9, a 4 MiB dictionary, as ps2-packer packs), its 8 size bytes
cut. A section holds made bytes that stand where OPL's .rodata has OPL_VERSION twice, as OPL builds it (Makefile
-DOPL_VERSION, src/gui.c "Open PS2 Loader %s", include/compatupd.h "OPL/" OPL_VERSION), and the strings of two
features: "BdmIndex" (the new Default Menu numbering's theme element) and "enable_bdm_hdd" (HDD (GPT/MBR)).

  beta-2271.elf              the current stub, sizes exact (ps2-packer from dca7c50 on): v1.2.0-Beta-2271-b3a2199,
                             BdmIndex and enable_bdm_hdd
  beta-2169-old-packer.elf   the current stub, originalSize 5 bytes more than the stream gives (ps2-packer before
                             dca7c50 wrote the size before trimming the section's trailing zeroes):
                             v1.2.0-Beta-2169-5a3ef8a, BdmIndex only
  v1.1.0-two-sections.elf    two sections, 5 and 4 bytes short (as OPL 1.0.0 is): v1.1.0 in the second, no feature
  fork-older-stub.elf        the older stub, whose entry is the stub's first byte, so no signature before the entry,
                             1 byte short: v1.2.0-Beta-1996-b6717a8-dirty, enable_bdm_hdd only
  beta-2271-not-packed.elf   not packed (as OPL's VARIANTS, built with NOT_PACKED=1): the section's bytes in the
                             PT_LOAD itself, v1.2.0-Beta-2271-b3a2199, both features
  daily-DB-2203.elf          a daily build's version, v1.2.0-Beta-DB-2203-aa531a8, 1 byte short, no feature
  no-version.elf             no OPL_VERSION at all
  two-versions.elf           two different versions, each twice: v1.2.0-Beta-2271-b3a2199 and v1.2.0-Beta-2254-9768fbf
  agent-only.elf             "OPL/v1.2.0-Beta-2271-b3a2199" without the same text standing alone
"""
import lzma
import struct

LZMA_SIGNATURE = 0x414D5A4C
STUB_BASE = 0x01D00000
SECTION_VA = 0x00100000


def strings(agents, alone, features):
    data = (b'\x00' * 64 + b'argv1\x00\x00\x00#LongName\x00\x00\x00\x00\x00\x00\x00APP\x00\x00\x00\x00\x00ELF\x00\x00\x00\x00\x00%.2f\x00\x00\x00\x00')
    for version in alone:
        data += version.encode() + b'\x00' * 8
    data += b'Open PS2 Loader %s\x00' + b'\x00' * 7 + b'/oplcl/sync.ashx?code=%s&device=%d\x00\x00\x00\x00\x00\x00'
    for version in agents:
        data += b'OPL/' + version.encode() + b'\x00' * 4
    data += b'%sAPPS\x00'
    for feature in features:
        data += b'\x00\x00\x00' + feature.encode() + b'\x00' * 4
    return data + b'\x01' * ((-len(data)) % 4)


def code(count):
    # Made bytes where code would be: a fixed LCG, so the fixtures come out the same each time.
    state, out = 12345, bytearray()
    for _ in range(count):
        state = (state * 1103515245 + 12345) & 0x7FFFFFFF
        out.append(state >> 16 & 0xFF)
    return bytes(out)


def lzma_section(payload):
    alone = lzma.compress(payload, format=lzma.FORMAT_ALONE, filters=[{'id': lzma.FILTER_LZMA1, 'preset': 9, 'dict_size': 1 << 22}])
    return alone[:5] + alone[13:]


def elf(entry, segment_va, segment, memsz):
    header = (b'\x7fELF\x01\x01\x01' + b'\x00' * 9
              + struct.pack('<HHIIIIIHHHHHH', 2, 8, 1, entry, 0x34, 0, 0, 0x34, 0x20, 1, 0x28, 0, 0))
    program = struct.pack('<8I', 1, 0x60, segment_va, segment_va, len(segment), memsz, 7, 0x10)
    out = header + program
    return out + b'\x00' * (0x60 - len(out)) + segment


def packed(sections, older_stub=False):
    """sections: (payload, bytes the stated size is too big by)."""
    data = struct.pack('<II', SECTION_VA + 0x40, len(sections))
    va = SECTION_VA
    for payload, short in sections:
        stream = lzma_section(payload)
        data += struct.pack('<4I', len(payload) + short, 0x100, va, len(stream)) + stream
        data += b'\x00' * ((-len(data)) % 4)
        va += len(payload) + short + 0x100
    data += b'\x00' * ((-len(data)) % 16)
    base = STUB_BASE - len(data)
    if older_stub:
        # The entry is the stub's first word (a "jr ra" here); the signature word sits further on, as in the 2023 stub.
        stub = b'\x08\x00\xe0\x03' + b'\x00' * 20 + struct.pack('<II', LZMA_SIGNATURE, base) + b'\x00' * 12
        entry = STUB_BASE
    else:
        stub = struct.pack('<II', LZMA_SIGNATURE, base) + b'\x00' * 20 + b'\x08\x00\xe0\x03' + b'\x00' * 12
        entry = STUB_BASE + 0x1C
    segment = data + stub
    return elf(entry, base, segment, len(segment) + 0x40)


def not_packed(payload):
    return elf(SECTION_VA, SECTION_VA, payload, len(payload) + 0x100)


BETA_2271 = 'v1.2.0-Beta-2271-b3a2199'
BOTH = ['BdmIndex', 'enable_bdm_hdd']

fixtures = {
    'beta-2271.elf': packed([(strings([BETA_2271], [BETA_2271], BOTH), 0)]),
    'beta-2169-old-packer.elf': packed([(strings(['v1.2.0-Beta-2169-5a3ef8a'], ['v1.2.0-Beta-2169-5a3ef8a'], ['BdmIndex']), 5)]),
    'v1.1.0-two-sections.elf': packed([(code(96), 5), (strings(['v1.1.0'], ['v1.1.0'], []), 4)]),
    'fork-older-stub.elf': packed([(strings(['v1.2.0-Beta-1996-b6717a8-dirty'], ['v1.2.0-Beta-1996-b6717a8-dirty'], ['enable_bdm_hdd']), 1)], older_stub=True),
    'beta-2271-not-packed.elf': not_packed(code(64) + strings([BETA_2271], [BETA_2271], BOTH)),
    'daily-DB-2203.elf': packed([(strings(['v1.2.0-Beta-DB-2203-aa531a8'], ['v1.2.0-Beta-DB-2203-aa531a8'], []), 1)]),
    'no-version.elf': packed([(strings([], [], BOTH), 0)]),
    'two-versions.elf': packed([(strings([BETA_2271, 'v1.2.0-Beta-2254-9768fbf'], [BETA_2271, 'v1.2.0-Beta-2254-9768fbf'], BOTH), 0)]),
    'agent-only.elf': packed([(strings([BETA_2271], [], BOTH), 0)]),
}

for name, content in fixtures.items():
    with open(name, 'wb') as out:
        out.write(content)
    print(name, len(content), 'bytes')
