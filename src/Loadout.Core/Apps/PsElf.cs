using System.Buffers.Binary;

namespace Loadout.Apps;

/// <summary>Tells a program the PS2 runs from any other file, by its ELF header.</summary>
public static class PsElf
{
    /// <summary>The ELF header's size in a 32-bit ELF.</summary>
    public const int HeaderBytes = 52;

    /// <summary>
    /// True for a program the PS2's EE runs: an ELF (<c>7F 'E' 'L' 'F'</c>) of 32 bits, little-endian, that can be
    /// started (<c>e_type</c> 2, EXEC) and is for MIPS (<c>e_machine</c> 8).
    /// </summary>
    public static bool IsPs2Elf(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= HeaderBytes
        && bytes.StartsWith("\u007FELF"u8)
        && bytes[4] == 1
        && bytes[5] == 1
        && BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]) == 2
        && BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]) == 8;
}
