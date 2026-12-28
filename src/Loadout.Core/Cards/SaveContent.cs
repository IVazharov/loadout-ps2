using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Loadout.Cards;

/// <summary>
/// A file of a save. <see cref="Name"/> holds the name's bytes one character each (Latin-1); <see cref="Mode"/> is the
/// entry's as a card keeps it, such as 0x8417; the times are UTC.
/// </summary>
public sealed record SaveFile(string Name, byte[] Data, ushort Mode, DateTime Created, DateTime Modified);

/// <summary>
/// A save: a folder on a card with its files, in the card's order, and the folders in it (<see cref="Folders"/>).
/// <see cref="Folder"/> holds the name's bytes one character each (Latin-1); <see cref="Mode"/> is the folder entry's, such
/// as 0x8427; the times are UTC.
/// </summary>
public sealed record SaveContent(string Folder, ushort Mode, DateTime Created, DateTime Modified, IReadOnlyList<SaveFile> Files)
{
    /// <summary>The folders in it, as homebrew has them; a game's save has none.</summary>
    public IReadOnlyList<SaveContent> Folders { get; init; } = [];

    /// <summary>The bytes of all its files, those of the folders in it too.</summary>
    public long Bytes => Files.Sum(file => (long)file.Data.Length) + Folders.Sum(folder => folder.Bytes);

    /// <summary>
    /// True for a folder that holds no file, in it or in a folder in it: what a write cut during its first file leaves. It is
    /// never a version of a save.
    /// </summary>
    public bool HoldsNoFile => Files.Count == 0 && Folders.All(folder => folder.HoldsNoFile);

    /// <summary>The <see cref="ContentHash"/> of a folder with nothing in it, the same for every save's.</summary>
    public static string EmptyHash { get; } = new SaveContent(string.Empty, 0, default, default, []).ContentHash;

    /// <summary>
    /// What the save holds, as lower-case hex SHA-256: two saves with the same files are the same, whatever their folder,
    /// modes and times. Over the files in the order of their paths' bytes (a name, or <c>folder/name</c> in a folder in the
    /// save): each path, a 0 byte, the size as 64 bits little-endian, the bytes. A folder that holds nothing counts as
    /// <c>folder/</c> with no bytes.
    /// </summary>
    public string ContentHash
    {
        get
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> size = stackalloc byte[9];
            foreach (var (path, data) in Contents(string.Empty).OrderBy(file => file.Path, StringComparer.Ordinal))
            {
                hash.AppendData(Encoding.Latin1.GetBytes(path));
                size[0] = 0;
                BinaryPrimitives.WriteInt64LittleEndian(size[1..], data.Length);
                hash.AppendData(size);
                hash.AppendData(data);
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
    }

    private IEnumerable<(string Path, byte[] Data)> Contents(string before) =>
    [
        .. Files.Select(file => (before + file.Name, file.Data)),
        .. Folders.SelectMany(folder => folder.Files.Count + folder.Folders.Count == 0
            ? [($"{before}{folder.Folder}/", [])]
            : folder.Contents($"{before}{folder.Folder}/")),
    ];
}

/// <summary>Everything on a card: the saves and other folders in its root, and the files beside them.</summary>
public sealed record CardContents(IReadOnlyList<SaveContent> Folders, IReadOnlyList<SaveFile> RootFiles);

/// <summary>
/// One change to a card's saves. <see cref="Title"/> and <see cref="BackupFile"/> are what a job's record keeps of it (the
/// save's title, and its backup on this PC); changing a card image doesn't use them.
/// </summary>
public abstract record CardOp
{
    public string Title { get; init; } = string.Empty;

    public string? BackupFile { get; init; }
}

/// <summary>Deletes a save, a folder in the card's root, with everything in it.</summary>
public sealed record DeleteSave(string Folder) : CardOp
{
    /// <summary>
    /// The <see cref="SaveContent.ContentHash"/> of the save as the job backed it up; null for one deleted for good, or
    /// with no backup of its own. A card on this PC refuses the delete, or the replace, when the save there now hashes
    /// otherwise (<see cref="CardChangedException"/>, nothing changed): it changed while the job asked.
    /// </summary>
    public string? ContentHash { get; init; }
}

/// <summary>Writes a save as a new folder in the card's root. A save is replaced by a <see cref="DeleteSave"/> of its folder first.</summary>
public sealed record WriteSave(SaveContent Save) : CardOp
{
    /// <summary>True when Restore… writes it: a write of it cut short is asked of as a restore.</summary>
    public bool Restores { get; init; }

    /// <summary>
    /// Called with the save's folder as the memory card lists it (<see cref="Ps2CardReader.ListedKeyOf"/>) once it read back as written: how
    /// a copy of a save known to be incomplete is known for one on that card too; null for any other save.
    /// </summary>
    internal Action<string>? Listed { get; init; }
}
