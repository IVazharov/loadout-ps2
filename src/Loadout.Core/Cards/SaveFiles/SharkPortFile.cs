using System.Buffers.Binary;

namespace Loadout.Cards;

/// <summary>
/// SharkPort's and X-Port's .sps and .xps, which are the same: three texts, then a descriptor of the folder and of each file,
/// each file's bytes after its own, then a checksum.
/// </summary>
internal static class SharkPortFile
{
    /// <summary>What a descriptor holds that a save needs; it gives its own length, which is more.</summary>
    private const int DescriptorBytes = 98;

    // The folder's own two entries, which its length counts.
    private const int OwnEntries = 2;

    internal static ReadOnlySpan<byte> Magic => "\u000D\0\0\0SharkPortSave"u8;

    internal static SaveContent Read(ReadOnlySpan<byte> bytes)
    {
        // After a word that says nothing, three texts (titles, a date, a comment), each after its length.
        long at = Magic.Length + 4;
        for (var i = 0; i < 3; i++)
        {
            at += 4L + SaveFileReader.Word(bytes, at);
        }

        var body = SaveFileReader.Part(bytes, at + 4, SaveFileReader.Word(bytes, at));
        var after = bytes[((int)at + 4 + body.Length)..];

        // The checksum may be missing, or 0, which is none.
        if (after.Length == 4 && SaveFileReader.Word(after, 0) is var checksum and not 0 && checksum != Checksum(body))
        {
            throw SaveFileReader.Damaged("its checksum");
        }

        long place = 0;
        var folder = Descriptor(body, ref place);
        var count = SaveFileReader.Word(folder, 0x42);
        if (!SaveFileReader.IsFolder(Mode(folder)) || count < OwnEntries)
        {
            throw SaveFileReader.Damaged("its folder");
        }

        var files = new SaveFileList();
        for (var i = OwnEntries; i < count; i++)
        {
            var file = Descriptor(body, ref place);
            var data = SaveFileReader.Part(body, place, SaveFileReader.Word(file, 0x42));
            place += data.Length;
            files.Add(file.Slice(2, 64), data, Mode(file), McLayout.ReadTime(file[0x52..]), McLayout.ReadTime(file[0x5A..]));
        }

        if (body[(int)place..].ContainsAnyExcept((byte)0))
        {
            throw SaveFileReader.Damaged("its count of files");
        }

        return new SaveContent(
            SaveFileReader.Name(folder.Slice(2, 64)),
            Mode(folder),
            McLayout.ReadTime(folder[0x52..]),
            McLayout.ReadTime(folder[0x5A..]),
            files.Files);
    }

    /// <summary>The checksum at the file's end, of the bytes from the folder's descriptor to the last file's end.</summary>
    internal static uint Checksum(ReadOnlySpan<byte> body)
    {
        var sum = 0u;
        foreach (var value in body)
        {
            sum += (uint)value << (int)(sum % 24);
        }

        return sum;
    }

    private static ReadOnlySpan<byte> Descriptor(ReadOnlySpan<byte> body, ref long place)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(SaveFileReader.Part(body, place, 2));
        var descriptor = SaveFileReader.Part(body, place, length);
        place += length;
        return length >= DescriptorBytes ? descriptor : throw SaveFileReader.Damaged("a descriptor");
    }

    // The one field that is big-endian.
    private static ushort Mode(ReadOnlySpan<byte> descriptor) => BinaryPrimitives.ReadUInt16BigEndian(descriptor[0x4E..]);
}
