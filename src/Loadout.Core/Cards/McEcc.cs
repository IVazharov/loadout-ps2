using System.Numerics;

namespace Loadout.Cards;

/// <summary>
/// The ECC a memory card keeps after each page, in its 16 spare bytes, as the PS2 writes it and PCSX2's .ps2 files hold it:
/// 3 bytes for each 128 bytes of the page, then 4 zeros. An erased page's spare bytes are erased with it (0xFF) and hold
/// none.
/// </summary>
public static class McEcc
{
    private const int PartBytes = 128;
    private const int Parts = McLayout.PageBytes / PartBytes;
    private const int CodeBytes = 3;

    // PCSX2 puts a checksum of its own in the first 8 bytes of a .ps2 file's second page when it closes the file, and leaves
    // the page's ECC as it was: the first code of that page says nothing.
    private const int ChecksumPage = 1;

    // The bits of a byte each bit of its column parity covers; bit 7 covers them all, and bit 3 none.
    private static readonly byte[] Covered = [0x55, 0x33, 0x0F, 0x00, 0xAA, 0xCC, 0xF0, 0xFF];

    private static readonly byte[] Parities = [.. Enumerable.Range(0, 256).Select(Parity)];

    /// <summary>The 16 spare bytes of a 512-byte page.</summary>
    public static void Compute(ReadOnlySpan<byte> page, Span<byte> spare16)
    {
        for (var part = 0; part < Parts; part++)
        {
            var column = 0x77;
            var line = 0x7F;
            var complement = 0x7F;
            for (var i = 0; i < PartBytes; i++)
            {
                var parity = Parities[page[(part * PartBytes) + i]];
                column ^= parity;
                if ((parity & 0x80) != 0)
                {
                    line ^= ~i;
                    complement ^= i;
                }
            }

            spare16[part * CodeBytes] = (byte)(column & 0x77);
            spare16[(part * CodeBytes) + 1] = (byte)(line & 0x7F);
            spare16[(part * CodeBytes) + 2] = (byte)(complement & 0x7F);
        }

        spare16[(Parts * CodeBytes)..McLayout.SpareBytes].Clear();
    }

    /// <summary>
    /// True for the codes <see cref="Compute"/> gives the page, whatever the bits that hold no code are (PCSX2's converter
    /// sets some at times), or for an erased page with erased spare bytes.
    /// </summary>
    public static bool Matches(ReadOnlySpan<byte> page, ReadOnlySpan<byte> spare16) => Matches(page, spare16, 0);

    /// <summary>True for a page of a card's file, with its spare bytes after it, that <see cref="Matches(ReadOnlySpan{byte}, ReadOnlySpan{byte})"/> takes, but for PCSX2's checksum in the second.</summary>
    internal static bool MatchesOnCard(long page, ReadOnlySpan<byte> bytes) =>
        Matches(bytes[..McLayout.PageBytes], bytes.Slice(McLayout.PageBytes, McLayout.SpareBytes), page == ChecksumPage ? 1 : 0);

    private static bool Matches(ReadOnlySpan<byte> page, ReadOnlySpan<byte> spare16, int firstPart)
    {
        if (!spare16.ContainsAnyExcept(McLayout.Erased))
        {
            return !page[(firstPart * PartBytes)..].ContainsAnyExcept(McLayout.Erased);
        }

        Span<byte> computed = stackalloc byte[McLayout.SpareBytes];
        Compute(page, computed);
        for (var i = firstPart * CodeBytes; i < Parts * CodeBytes; i++)
        {
            if (((computed[i] ^ spare16[i]) & (i % CodeBytes == 0 ? 0x77 : 0x7F)) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static byte Parity(int value)
    {
        var parity = 0;
        for (var bit = 0; bit < Covered.Length; bit++)
        {
            parity |= (BitOperations.PopCount((uint)(value & Covered[bit])) & 1) << bit;
        }

        return (byte)parity;
    }
}
