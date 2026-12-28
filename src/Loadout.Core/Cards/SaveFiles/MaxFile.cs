using Loadout.Bay;
using Loadout.Discs;

namespace Loadout.Cards;

/// <summary>
/// Action Replay MAX's .max: a header with the folder's name and how many files there are, then an LZARI stream of each file's
/// size, name and bytes. It keeps no times or modes.
/// </summary>
internal static class MaxFile
{
    // The size the stream unpacks to, which is also the stream's own start.
    private const int Stream = 0x58;
    private const int Checksum = 0x0C;

    internal static ReadOnlySpan<byte> Magic => "Ps2PowerSave"u8;

    internal static SaveContent Read(ReadOnlySpan<byte> bytes)
    {
        // LZARI can't tell damage, so this is the only check; 0 is a file without it.
        var checksum = SaveFileReader.Word(bytes, Checksum);
        if (checksum != 0 && checksum != ChecksumOf(bytes))
        {
            throw SaveFileReader.Damaged("its checksum");
        }

        // The size it gives for the packed bytes is often wrong, and real ones have zeros after the stream: it goes to the end.
        var count = SaveFileReader.Word(bytes, 0x54);
        var content = new ReadOnlySpan<byte>(Lzari.Decode(SaveFileReader.Part(bytes, Stream, bytes.Length - Stream)));
        var files = new SaveFileList();
        long at = 0;
        for (var i = 0u; i < count; i++)
        {
            var length = SaveFileReader.Word(content, at);
            var name = SaveFileReader.Part(content, at + 4, 32);
            var data = SaveFileReader.Part(content, at + 36, length);
            files.Add(name, data, SaveFileReader.UsualFileMode, BayWire.PathEpoch, BayWire.PathEpoch);

            // The next one is at 8 past a multiple of 16; the padding after the last may be missing.
            at += 36 + length;
            at = ((at + 8 + 15) / 16 * 16) - 8;
        }

        if (at < content.Length && content[(int)at..].ContainsAnyExcept((byte)0))
        {
            throw SaveFileReader.Damaged("its count of files");
        }

        return new SaveContent(SaveFileReader.Name(bytes.Slice(0x10, 32)), SaveFileReader.UsualFolderMode, BayWire.PathEpoch, BayWire.PathEpoch, files.Files);
    }

    // The CRC-32 of the whole file, with its own field as 0.
    private static uint ChecksumOf(ReadOnlySpan<byte> bytes)
    {
        var crc = Crc32Ieee.Append(Crc32Ieee.Start, bytes[..Checksum]);
        crc = Crc32Ieee.Append(crc, [0, 0, 0, 0]);
        return Crc32Ieee.Finish(Crc32Ieee.Append(crc, bytes[(Checksum + 4)..]));
    }
}
