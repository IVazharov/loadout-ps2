namespace Loadout.Cards;

/// <summary>
/// The .psv a PS3 keeps a PS2 save in, as Apollo's save database has them: a header, an entry for each file with where its
/// bytes are, then the bytes. Its signature is for the PS3, and isn't checked.
/// </summary>
internal static class PsvFile
{
    // The type at 0x3C: a PS2 save. A PS1 save's is 1.
    private const uint Ps2Save = 2;

    private const int FirstEntry = 0xA0;
    private const int EntryBytes = 60;

    internal static ReadOnlySpan<byte> Magic => "\0VSP"u8;

    internal static SaveContent Read(ReadOnlySpan<byte> bytes)
    {
        var header = SaveFileReader.Part(bytes, 0, FirstEntry);
        var mode = (ushort)SaveFileReader.Word(header, 0x7C);
        if (SaveFileReader.Word(header, 0x3C) != Ps2Save || !SaveFileReader.IsFolder(mode))
        {
            throw SaveFileReader.Damaged("it isn't a PS2 save");
        }

        // The folder's own count has its own two entries too.
        var count = SaveFileReader.Word(header, 0x64);
        if (SaveFileReader.Word(header, 0x78) != count + 2L)
        {
            throw SaveFileReader.Damaged("its count of files");
        }

        var files = new SaveFileList();
        var left = bytes.Length;
        var parts = new List<(long Start, long End)> { (0, FirstEntry + ((long)EntryBytes * count)), (bytes.Length, bytes.Length) };
        for (var i = 0u; i < count; i++)
        {
            var entry = SaveFileReader.Part(bytes, FirstEntry + ((long)EntryBytes * i), EntryBytes);
            var start = SaveFileReader.Word(entry, 0x38);
            var data = SaveFileReader.Part(bytes, start, SaveFileReader.Word(entry, 0x10));
            parts.Add((start, start + data.Length));

            // Files that share their bytes could hold far more than the file does.
            left -= data.Length;
            if (left < 0)
            {
                throw SaveFileReader.Damaged("its files");
            }

            files.Add(entry.Slice(0x18, 32), data, (ushort)SaveFileReader.Word(entry, 0x14), McLayout.ReadTime(entry), McLayout.ReadTime(entry[8..]));
        }

        // Bytes that are no entry's and no file's would be of a file the counts leave out.
        var place = 0L;
        foreach (var (start, end) in parts.Order())
        {
            if (start > place && !SaveFileReader.IsPadding(bytes[(int)place..(int)start]))
            {
                throw SaveFileReader.Damaged("its count of files");
            }

            place = Math.Max(place, end);
        }

        return new SaveContent(
            SaveFileReader.Name(header.Slice(0x80, 32)),
            mode,
            McLayout.ReadTime(header[0x68..]),
            McLayout.ReadTime(header[0x70..]),
            files.Files);
    }
}
