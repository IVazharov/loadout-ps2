using System.Buffers.Binary;
using System.Text;

namespace Loadout.Cards;

/// <summary>A save file as it was read: its save, or why it isn't one.</summary>
public sealed record SaveFileRead(SaveContent? Save, string? Problem);

/// <summary>
/// Reads a save from a file of one of the formats people share: .psu (EMS and wLaunchELF), .max (Action Replay MAX), .cbs
/// (CodeBreaker), .sps and .xps (SharkPort and X-Port, the same format) and .psv (a PS3's copy of a PS2 save).
/// </summary>
public static class SaveFileReader
{
    /// <summary>The most a save's files hold, and the most a packed one unpacks to: as much as the largest memory card.</summary>
    internal const int MostBytes = 64 << 20;

    /// <summary>The modes a card gives a save's files and its folder, for a format that keeps none.</summary>
    internal const ushort UsualFileMode = 0x8497;

    internal const ushort UsualFolderMode = 0x8427;

    // The most characters a name on a card has.
    private const int MostNameCharacters = 31;

    // Of a mode: that there is such an entry, and that it is a file or a folder.
    private const int FileBit = 0x0010;
    private const int KindBits = McLayout.Exists | McLayout.Folder | FileBit;

    /// <summary>
    /// The save in a file, by the file's bytes: its name only names it in <see cref="SaveFileRead.Problem"/>. Nothing is thrown
    /// for a file that isn't a save, or that lies.
    /// </summary>
    public static SaveFileRead Read(string fileName, ReadOnlySpan<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        try
        {
            var save = bytes switch
            {
                _ when bytes.StartsWith(PsvFile.Magic) => PsvFile.Read(bytes),
                _ when bytes.StartsWith(MaxFile.Magic) => MaxFile.Read(bytes),
                _ when bytes.StartsWith(CbsFile.Magic) => CbsFile.Read(bytes),
                _ when bytes.StartsWith(SharkPortFile.Magic) => SharkPortFile.Read(bytes),
                _ => Psu.Read(bytes),
            };
            return new SaveFileRead(save, null);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return new SaveFileRead(null, $"{fileName} isn't a PS2 save Loadout can read, or it's damaged.");
        }
    }

    /// <summary>
    /// The save in a file on this PC, as Add from a file… reads it (off the UI thread): a file larger than any save could be in
    /// any format, twice <see cref="MostBytes"/>, isn't read into memory, and isn't a save; one that can't be opened says why
    /// (wording for the UX review), never with its path.
    /// </summary>
    public static SaveFileRead ReadFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var name = Path.GetFileName(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 2L * MostBytes)
            {
                return new SaveFileRead(null, $"{name} isn't a PS2 save Loadout can read, or it's damaged.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return Read(name, bytes);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SaveFileRead(null, $"Loadout can't open {name}: it isn't there any more.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SaveFileRead(null, $"Loadout can't open {name}: {CardTexts.PathFree(ex.Message, path).TrimEnd().TrimEnd('.')}.");
        }
    }

    internal static bool IsFile(ushort mode) => (mode & KindBits) == (McLayout.Exists | FileBit);

    internal static bool IsFolder(ushort mode) => (mode & KindBits) == (McLayout.Exists | McLayout.Folder);

    /// <summary>
    /// True for a name, its bytes one character each, that stays in its folder and that a card has the room for. A card may
    /// still not hold it, as one with a colon: that is for whoever writes it.
    /// </summary>
    internal static bool IsName(string name) =>
        name.Length is > 0 and <= MostNameCharacters && name is not ("." or "..") && name.All(character => character is > '\0' and <= (char)0xFF and not ('/' or '\\'));

    /// <summary>The name in a field, up to its first 0: one that <see cref="IsName"/> takes.</summary>
    internal static string Name(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        var name = Encoding.Latin1.GetString(end >= 0 ? field[..end] : field);
        return IsName(name) ? name : throw Damaged("a name");
    }

    /// <summary>Part of a file, which it must hold whole.</summary>
    internal static ReadOnlySpan<byte> Part(ReadOnlySpan<byte> bytes, long start, long length) =>
        start <= bytes.Length && length <= bytes.Length - start ? bytes.Slice((int)start, (int)length) : throw Damaged("a size");

    internal static uint Word(ReadOnlySpan<byte> bytes, long start) => BinaryPrimitives.ReadUInt32LittleEndian(Part(bytes, start, 4));

    /// <summary>True for bytes that hold nothing, as tools fill with: none of them is an entry of a file.</summary>
    internal static bool IsPadding(ReadOnlySpan<byte> bytes) => !bytes.ContainsAnyExcept<byte>(0, 0xFF, 0xCD);

    internal static InvalidDataException Damaged(string what) => new($"The save file is damaged: {what}.");
}

/// <summary>The files of a save as they are read: with no name twice, and no more bytes than a card holds.</summary>
internal sealed class SaveFileList
{
    private readonly List<SaveFile> _files = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private long _bytes;

    internal IReadOnlyList<SaveFile> Files => _files;

    internal void Add(ReadOnlySpan<byte> name, ReadOnlySpan<byte> data, ushort mode, DateTime created, DateTime modified)
    {
        _bytes += data.Length;
        var text = SaveFileReader.Name(name);
        if (_bytes > SaveFileReader.MostBytes || !_names.Add(text) || !SaveFileReader.IsFile(mode))
        {
            throw SaveFileReader.Damaged("its files");
        }

        _files.Add(new SaveFile(text, data.ToArray(), mode, created, modified));
    }
}
