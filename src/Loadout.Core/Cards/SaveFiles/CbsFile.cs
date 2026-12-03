using System.Buffers.Binary;
using System.IO.Compression;

namespace Loadout.Cards;

/// <summary>
/// CodeBreaker's .cbs: a header with the folder's name, times and mode, then each file's header and bytes, deflated (zlib) and
/// put through RC4.
/// </summary>
internal static class CbsFile
{
    // The header has been 0x128 bytes; what a save needs of it ends here.
    private const int LeastHeaderBytes = 0x5C;

    private const int EntryBytes = 64;

    // Of a zlib header's second byte.
    private const int PresetDictionary = 0x20;

    internal static ReadOnlySpan<byte> Magic => "CFU\0"u8;

    /// <summary>
    /// The state CodeBreaker's RC4 starts from, which is no key to make one from. As Ross Ridge's mymc published it: see
    /// ThirdParty/Mymc.
    /// </summary>
    internal static ReadOnlySpan<byte> InitialState =>
    [
        0x5F, 0x1F, 0x85, 0x6F, 0x31, 0xAA, 0x3B, 0x18, 0x21, 0xB9, 0xCE, 0x1C, 0x07, 0x4C, 0x9C, 0xB4,
        0x81, 0xB8, 0xEF, 0x98, 0x59, 0xAE, 0xF9, 0x26, 0xE3, 0x80, 0xA3, 0x29, 0x2D, 0x73, 0x51, 0x62,
        0x7C, 0x64, 0x46, 0xF4, 0x34, 0x1A, 0xF6, 0xE1, 0xBA, 0x3A, 0x0D, 0x82, 0x79, 0x0A, 0x5C, 0x16,
        0x71, 0x49, 0x8E, 0xAC, 0x8C, 0x9F, 0x35, 0x19, 0x45, 0x94, 0x3F, 0x56, 0x0C, 0x91, 0x00, 0x0B,
        0xD7, 0xB0, 0xDD, 0x39, 0x66, 0xA1, 0x76, 0x52, 0x13, 0x57, 0xF3, 0xBB, 0x4E, 0xE5, 0xDC, 0xF0,
        0x65, 0x84, 0xB2, 0xD6, 0xDF, 0x15, 0x3C, 0x63, 0x1D, 0x89, 0x14, 0xBD, 0xD2, 0x36, 0xFE, 0xB1,
        0xCA, 0x8B, 0xA4, 0xC6, 0x9E, 0x67, 0x47, 0x37, 0x42, 0x6D, 0x6A, 0x03, 0x92, 0x70, 0x05, 0x7D,
        0x96, 0x2F, 0x40, 0x90, 0xC4, 0xF1, 0x3E, 0x3D, 0x01, 0xF7, 0x68, 0x1E, 0xC3, 0xFC, 0x72, 0xB5,
        0x54, 0xCF, 0xE7, 0x41, 0xE4, 0x4D, 0x83, 0x55, 0x12, 0x22, 0x09, 0x78, 0xFA, 0xDE, 0xA7, 0x06,
        0x08, 0x23, 0xBF, 0x0F, 0xCC, 0xC1, 0x97, 0x61, 0xC5, 0x4A, 0xE6, 0xA0, 0x11, 0xC2, 0xEA, 0x74,
        0x02, 0x87, 0xD5, 0xD1, 0x9D, 0xB7, 0x7E, 0x38, 0x60, 0x53, 0x95, 0x8D, 0x25, 0x77, 0x10, 0x5E,
        0x9B, 0x7F, 0xD8, 0x6E, 0xDA, 0xA2, 0x2E, 0x20, 0x4F, 0xCD, 0x8F, 0xCB, 0xBE, 0x5A, 0xE0, 0xED,
        0x2C, 0x9A, 0xD4, 0xE2, 0xAF, 0xD0, 0xA9, 0xE8, 0xAD, 0x7A, 0xBC, 0xA8, 0xF2, 0xEE, 0xEB, 0xF5,
        0xA6, 0x99, 0x28, 0x24, 0x6C, 0x2B, 0x75, 0x5D, 0xF8, 0xD3, 0x86, 0x17, 0xFB, 0xC0, 0x7B, 0xB3,
        0x58, 0xDB, 0xC7, 0x4B, 0xFF, 0x04, 0x50, 0xE9, 0x88, 0x69, 0xC9, 0x2A, 0xAB, 0xFD, 0x5B, 0x1B,
        0x8A, 0xD9, 0xEC, 0x27, 0x44, 0x0E, 0x33, 0xC8, 0x6B, 0x93, 0x32, 0x48, 0xB6, 0x30, 0x43, 0xA5,
    ];

    internal static SaveContent Read(ReadOnlySpan<byte> bytes)
    {
        var header = SaveFileReader.Word(bytes, 8);
        if (header < LeastHeaderBytes)
        {
            throw SaveFileReader.Damaged("its header");
        }

        var folder = SaveFileReader.Name(SaveFileReader.Part(bytes, 0, header).Slice(0x14, 32));
        var content = new ReadOnlySpan<byte>(Inflate(Decrypt(SaveFileReader.Part(bytes, header, bytes.Length - header))));
        var files = new SaveFileList();
        var at = 0;
        while (content.Length - at >= EntryBytes)
        {
            var entry = content.Slice(at, EntryBytes);
            var data = SaveFileReader.Part(content, at + EntryBytes, SaveFileReader.Word(entry, 0x10));
            at += EntryBytes + data.Length;
            files.Add(entry[0x20..], data, (ushort)SaveFileReader.Word(entry, 0x14), McLayout.ReadTime(entry), McLayout.ReadTime(entry[8..]));
        }

        if (content[at..].ContainsAnyExcept((byte)0))
        {
            throw SaveFileReader.Damaged("its last file");
        }

        return new SaveContent(folder, FolderMode(bytes), McLayout.ReadTime(bytes[0x34..]), McLayout.ReadTime(bytes[0x3C..]), files.Files);
    }

    /// <summary>The body's bytes, out of RC4 or into it.</summary>
    internal static byte[] Decrypt(ReadOnlySpan<byte> body)
    {
        if (body.Length > SaveFileReader.MostBytes)
        {
            throw SaveFileReader.Damaged("its size");
        }

        Span<byte> state = stackalloc byte[256];
        InitialState.CopyTo(state);
        var bytes = new byte[body.Length];
        byte i = 0;
        byte j = 0;
        for (var at = 0; at < bytes.Length; at++)
        {
            i++;
            j += state[i];
            (state[i], state[j]) = (state[j], state[i]);
            bytes[at] = (byte)(body[at] ^ state[(byte)(state[i] + state[j])]);
        }

        return bytes;
    }

    // Tools differ on where the folder's mode is, so the one of the two that is a folder's.
    private static ushort FolderMode(ReadOnlySpan<byte> bytes)
    {
        var mode = (ushort)SaveFileReader.Word(bytes, 0x48);
        var other = (ushort)SaveFileReader.Word(bytes, 0x4C);
        return SaveFileReader.IsFolder(mode) ? mode : SaveFileReader.IsFolder(other) ? other : SaveFileReader.UsualFolderMode;
    }

    private static byte[] Inflate(byte[] body)
    {
        // CodeBreaker presets no dictionary, and .NET answers a header that asks for one with another exception than it does
        // for other damage.
        if (body.Length < 2 || (body[1] & PresetDictionary) != 0)
        {
            throw SaveFileReader.Damaged("its stream's header");
        }

        using var zlib = new ZLibStream(new MemoryStream(body), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[1 << 16];
        try
        {
            for (int read; (read = zlib.Read(buffer, 0, (int)Math.Min(buffer.Length, SaveFileReader.MostBytes + 1 - output.Length))) > 0;)
            {
                output.Write(buffer, 0, read);
                if (output.Length > SaveFileReader.MostBytes)
                {
                    throw SaveFileReader.Damaged("its unpacked size");
                }
            }
        }
        catch (IOException ex)
        {
            throw new InvalidDataException("The save file is damaged: its stream.", ex);
        }

        // ZLibStream checks a stream's checksum, but gives what there is of one that is cut short. The checksum's bytes follow
        // what they are of, so a whole stream has them.
        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, Adler32(output.GetBuffer().AsSpan(0, (int)output.Length)));
        return body.AsSpan().IndexOf(checksum) >= 0 ? output.ToArray() : throw SaveFileReader.Damaged("its stream ends early");
    }

    private static uint Adler32(ReadOnlySpan<byte> bytes)
    {
        const uint Modulus = 65521;
        var (a, b) = (1u, 0u);
        foreach (var value in bytes)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }
}
