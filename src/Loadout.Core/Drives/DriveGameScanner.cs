using System.Globalization;
using Loadout.Core;
using Loadout.Images;
using Loadout.Images.Zso;

namespace Loadout.Drives;

/// <summary>
/// A game on a drive, as OPL and NHDDL find it: an iso or zso file directly in <c>DVD\</c> or <c>CD\</c>. Its disc ID
/// comes from an OPL-style name (<c>SLUS_208.18.Bionicle.iso</c>), else from the iso itself; its title is the rest of
/// the name, as the loaders show it.
/// </summary>
public sealed record DriveGame(string Folder, string FileName, string Title, string DiscId, long Bytes, string? ArtPath)
{
    /// <summary>True for a game split in USBExtreme parts and listed in <c>ul.cfg</c>; its file name is its first part's.</summary>
    public bool IsUsbExtreme { get; init; }

    /// <summary>The file's place on the drive, such as <c>DVD\SLUS_208.18.Bionicle.iso</c>, or a split game's first part.</summary>
    public string RelativePath => IsUsbExtreme ? FileName : Folder + @"\" + FileName;

    /// <summary>CD or DVD, by the folder the game is in.</summary>
    public string DiscTypeLabel => Folder;

    /// <summary>The file's size in GB (2^30 bytes, as Windows counts).</summary>
    public string SizeLabel => (Bytes / (double)(1L << 30)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";

    /// <summary>True when the name starts with the disc ID, the form every OPL version lists.</summary>
    public bool NamedWithId => FileName.Length > 12 && Loadout.Core.DiscId.TryParse(FileName[..11], out _) && FileName[11] == '.';

    /// <summary>True for a game compressed as ZSO, which only OPL reads.</summary>
    public bool IsZso => !IsUsbExtreme && FileName.EndsWith(".zso", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file NHDDL's settings are named after, or null for a game NHDDL can't read (split or ZSO).</summary>
    public string? NhddlFileName => IsUsbExtreme || IsZso ? null : FileName;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Title;
}

/// <summary>Reads the games on a drive.</summary>
public static class DriveGameScanner
{
    private static readonly string[] Folders = ["DVD", "CD"];

    /// <summary>The games in the drive's DVD and CD folders, by title; an empty list when it has none.</summary>
    public static IReadOnlyList<DriveGame> Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        var games = new List<DriveGame>();
        foreach (var folder in Folders)
        {
            var directory = Path.Combine(root, folder);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var extension = Path.GetExtension(file);
                if (!extension.Equals(".iso", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".zso", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                games.Add(Read(root, folder, file, extension));
            }
        }

        games.AddRange(ReadUsbExtreme(root, cancellationToken));
        games.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
        return games;
    }

    private static DriveGame Read(string root, string folder, string file, string extension)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var title = name;
        DiscId? id = null;
        if (name.Length > 12 && name[11] == '.' && DiscId.TryParse(name[..11], out var named))
        {
            id = named;
            title = name[12..];
        }
        else if (extension.Equals(".iso", StringComparison.OrdinalIgnoreCase))
        {
            // A plain name: the ID is in the iso's SYSTEM.CNF, as NHDDL and OPL 1.1 read it.
            id = Iso9660Image.Read(file, null, string.Equals(folder, "CD", StringComparison.Ordinal)).DiscId;
        }
        else
        {
            // A plain-named zso: the same, from the image inside it, as OPL 1.2 reads it.
            try
            {
                using var stream = File.OpenRead(file);
                using var image = new ZsoImageStream(stream, leaveOpen: true);
                id = Iso9660Image.Read(image, file, null, string.Equals(folder, "CD", StringComparison.Ordinal)).DiscId;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                id = null;
            }
        }

        long bytes;
        try
        {
            bytes = new FileInfo(file).Length;
        }
        catch (IOException)
        {
            bytes = 0;
        }

        return new DriveGame(folder, Path.GetFileName(file), title, id?.Canonical ?? "", bytes, id is { } found ? CoverOf(root, found) : null);
    }

    // The games ul.cfg lists, each as big as its parts on the drive.
    private static IEnumerable<DriveGame> ReadUsbExtreme(string root, CancellationToken cancellationToken)
    {
        var list = Path.Combine(root, UsbExtreme.ListName);
        byte[] bytes;
        try
        {
            bytes = File.Exists(list) ? File.ReadAllBytes(list) : [];
        }
        catch (IOException)
        {
            bytes = [];
        }

        foreach (var game in UsbExtreme.Read(bytes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!DiscId.TryParse(game.Startup, out var id))
            {
                continue;
            }

            var parts = UsbExtreme.FindParts(root, game.Name, id);
            var size = parts.Sum(part => new FileInfo(Path.Combine(root, part)) is { Exists: true } file ? file.Length : 0);
            yield return new DriveGame(game.IsCd ? "CD" : "DVD", parts.Count > 0 ? parts[0] : UsbExtreme.PartFile(game.Name, id, 0), game.Name, id.Canonical, size, CoverOf(root, id))
            {
                IsUsbExtreme = true,
            };
        }
    }

    /// <summary>The cover the drive has for a game, as OPL and NHDDL look for it; null for none.</summary>
    public static string? CoverOf(string root, DiscId id)
    {
        foreach (var extension in new[] { ".png", ".jpg" })
        {
            var path = Path.Combine(root, "ART", id.OplFileStem + "_COV" + extension);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }
}
