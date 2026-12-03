using System.Buffers.Binary;
using System.Text;

namespace Loadout.Cards;

/// <summary>
/// The .psu of the EMS adapter and wLaunchELF: a 512-byte entry, as a card's, for the folder, its "." and "..", and each
/// file, whose bytes follow its entry to a whole 1 KiB. It has no magic.
/// </summary>
public static class Psu
{
    private const int EntryBytes = McLayout.EntryBytes;
    private const int DataUnit = 1024;

    // Where an entry keeps its name and its times.
    private const int Name = 64;
    private const int Created = 8;
    private const int Modified = 24;

    // The folder's own two entries, which its length counts.
    private const int OwnEntries = 2;

    /// <summary>
    /// The save as a .psu, as wLaunchELF writes one. A mode that isn't a file's or a folder's, as a listing without modes
    /// gives, becomes the usual one. Throws <see cref="InvalidOperationException"/> for a save that a .psu Loadout reads can't
    /// hold: one with folders in it, with a name over 31 bytes or that isn't one, with a name twice, or over 64 MB.
    /// </summary>
    public static byte[] Write(SaveContent save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.Folders.Count > 0 || save.Bytes > SaveFileReader.MostBytes || !SaveFileReader.IsName(save.Folder)
            || !save.Files.All(file => SaveFileReader.IsName(file.Name)) || save.Files.DistinctBy(file => file.Name).Count() != save.Files.Count)
        {
            throw new InvalidOperationException("A .psu file can't hold this save.");
        }

        var bytes = new byte[((1 + OwnEntries + save.Files.Count) * EntryBytes) + save.Files.Sum(file => WithPadding(file.Data.Length))];
        var mode = SaveFileReader.IsFolder(save.Mode) ? save.Mode : SaveFileReader.UsualFolderMode;
        WriteEntry(bytes, mode, save.Files.Count + OwnEntries, save.Created, save.Modified, save.Folder);
        WriteEntry(bytes.AsSpan(EntryBytes), SaveFileReader.UsualFolderMode, 0, save.Created, save.Modified, ".");
        WriteEntry(bytes.AsSpan(2 * EntryBytes), SaveFileReader.UsualFolderMode, 0, save.Created, save.Modified, "..");
        var at = (1 + OwnEntries) * EntryBytes;
        foreach (var file in save.Files)
        {
            WriteEntry(bytes.AsSpan(at), SaveFileReader.IsFile(file.Mode) ? file.Mode : SaveFileReader.UsualFileMode, file.Data.Length, file.Created, file.Modified, file.Name);
            at += EntryBytes;
            file.Data.CopyTo(bytes.AsSpan(at));
            bytes.AsSpan(at + file.Data.Length, WithPadding(file.Data.Length) - file.Data.Length).Fill(0xFF);
            at += WithPadding(file.Data.Length);
        }

        return bytes;
    }

    internal static SaveContent Read(ReadOnlySpan<byte> bytes)
    {
        var folder = Entry(bytes, 0);
        var count = SaveFileReader.Word(folder, 4);
        if (!SaveFileReader.IsFolder(Mode(folder)) || count < OwnEntries || !IsOwn(Entry(bytes, EntryBytes), ".") || !IsOwn(Entry(bytes, 2 * EntryBytes), ".."))
        {
            throw SaveFileReader.Damaged("it isn't a .psu");
        }

        // EMS's entries of a folder's own two may have what the card had in them. A folder in a save has no place in a .psu.
        var files = new SaveFileList();
        long at = (1 + OwnEntries) * EntryBytes;
        for (var i = OwnEntries; i < count; i++)
        {
            var entry = Entry(bytes, at);
            at += EntryBytes;
            if (IsOwn(entry, ".") || IsOwn(entry, ".."))
            {
                continue;
            }

            var data = SaveFileReader.Part(bytes, at, SaveFileReader.Word(entry, 4));
            files.Add(entry.Slice(Name, 32), data, Mode(entry), McLayout.ReadTime(entry[Created..]), McLayout.ReadTime(entry[Modified..]));

            // The last file's padding may be missing.
            at += WithPadding(data.Length);
        }

        // Another entry would be a file the count leaves out.
        if (at < bytes.Length && !SaveFileReader.IsPadding(bytes[(int)at..]))
        {
            throw SaveFileReader.Damaged("its count of files");
        }

        return new SaveContent(
            SaveFileReader.Name(folder.Slice(Name, 32)),
            Mode(folder),
            McLayout.ReadTime(folder[Created..]),
            McLayout.ReadTime(folder[Modified..]),
            files.Files);
    }

    private static ReadOnlySpan<byte> Entry(ReadOnlySpan<byte> bytes, long at) => SaveFileReader.Part(bytes, at, EntryBytes);

    private static ushort Mode(ReadOnlySpan<byte> entry) => BinaryPrimitives.ReadUInt16LittleEndian(entry);

    private static bool IsOwn(ReadOnlySpan<byte> entry, string name) => SaveFileReader.IsFolder(Mode(entry)) && McLayout.ReadName(entry) == name;

    private static int WithPadding(int length) => (length + DataUnit - 1) / DataUnit * DataUnit;

    private static void WriteEntry(Span<byte> entry, ushort mode, int length, DateTime created, DateTime modified, string name)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(entry, mode);
        BinaryPrimitives.WriteInt32LittleEndian(entry[4..], length);
        WriteTime(entry[Created..], created);
        WriteTime(entry[Modified..], modified);
        Encoding.Latin1.GetBytes(name, entry[Name..]);
    }

    private static void WriteTime(Span<byte> field, DateTime utc)
    {
        var time = utc + McLayout.JapanTime;
        (field[1], field[2], field[3]) = ((byte)time.Second, (byte)time.Minute, (byte)time.Hour);
        (field[4], field[5]) = ((byte)time.Day, (byte)time.Month);
        BinaryPrimitives.WriteUInt16LittleEndian(field[6..], (ushort)time.Year);
    }
}
