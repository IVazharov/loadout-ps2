using System.Text;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Discs;

/// <summary>
/// The files of one backed-up disc, all named after it in one folder: the copy (.iso for a DVD; .bin and .cue for a CD, as
/// Redump keeps them; or a .chd in their place), its report (.report.txt), its hashes (.hashes.txt), its map for going on
/// (.map) and the map as a picture (.map.png).
/// </summary>
public sealed record DiscBackupFiles(string Folder, string Name, bool IsCd = false)
{
    public const string ImageExtension = ".iso";

    public const string CdImageExtension = ".bin";

    public const string ChdExtension = ".chd";

    /// <summary>What <see cref="ImagePending"/> holds once the image is made and reads back the same: the chd only waits to go.</summary>
    public const string ImageMadeMark = "made";

    /// <summary>The copy as it is read: an .iso, or a CD's .bin. A copy kept as a chd has it only until the chd is made.</summary>
    public string Image => Path.Combine(Folder, Name + (IsCd ? CdImageExtension : ImageExtension));

    /// <summary>A CD's cue sheet, which names its .bin.</summary>
    public string Cue => Path.Combine(Folder, Name + ".cue");

    /// <summary>The copy compressed, which takes the place of the .iso, or of a CD's .bin and .cue, once it reads back the same.</summary>
    public string Chd => Path.Combine(Folder, Name + ChdExtension);

    /// <summary>A chd being written; it becomes <see cref="Chd"/> once it reads back the same as the copy.</summary>
    public string ChdPart => Path.Combine(Folder, Name + ChdExtension + ".part");

    /// <summary>Says the copy is to become a chd, so that compressing it starts again after Loadout was closed.</summary>
    public string ChdPending => Path.Combine(Folder, Name + ChdExtension + ".pending");

    /// <summary>The files a chd takes the place of: the .iso, or a CD's .bin and .cue.</summary>
    public IReadOnlyList<string> Uncompressed => IsCd ? [Image, Cue] : [Image];

    /// <summary>An .iso or .bin being written from the chd; it becomes <see cref="Image"/> once it reads back the same.</summary>
    public string ImagePart => Image + ".part";

    /// <summary>
    /// Says the chd is to become an .iso (a CD's .bin and .cue) again, so converting it starts again after Loadout was
    /// closed. Empty while that waits or runs; <see cref="ImageMadeMark"/> once the image is made and reads back the same,
    /// when the image is the copy and the chd only waits to be removed.
    /// </summary>
    public string ImagePending => Image + ".pending";

    /// <summary>
    /// Whether the chd is the copy: it is there, and no image converted back from it has taken its place. A chd is only
    /// given its name once it reads back the same, and an image converted back from one is only marked made likewise; an
    /// image merely left beside a chd is not the copy.
    /// </summary>
    public bool ChdIsTheCopy() => File.Exists(Chd) && !ChdWaitsToGo();

    /// <summary>An image converted back from the chd is the copy, and the chd only waits to be removed.</summary>
    public bool ChdWaitsToGo() => File.Exists(Chd) && File.Exists(Image) && ImageMade();

    /// <summary>
    /// Whether the image is there with room for all of the disc's sectors, as a copy gives it from its start: else what its map
    /// calls read isn't in it, as when it was moved away or deleted, and the copy can't go on from the map.
    /// </summary>
    public bool HasWholeImage(long sectors) =>
        new FileInfo(Image) is { Exists: true } image && image.Length >= sectors * (IsCd ? 2352L : DiscSectors.Size);

    private bool ImageMade()
    {
        try
        {
            return File.Exists(ImagePending) && File.ReadAllText(ImagePending).Trim() == ImageMadeMark;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string Report => Path.Combine(Folder, Name + ".report.txt");

    public string Hashes => Path.Combine(Folder, Name + ".hashes.txt");

    public string Map => Path.Combine(Folder, Name + ".map");

    public string MapPicture => Path.Combine(Folder, Name + ".map.png");

    public IReadOnlyList<string> All => IsCd
        ? [Image, Cue, Chd, ChdPart, ChdPending, ImagePart, ImagePending, Report, Hashes, Map, MapPicture]
        : [Image, Chd, ChdPart, ChdPending, ImagePart, ImagePending, Report, Hashes, Map, MapPicture];

    /// <summary>A one-track CD's cue sheet as Redump writes it, so it matches Redump's .cue byte for byte.</summary>
    public string CueText(int mode) => $"FILE \"{Name}{CdImageExtension}\" BINARY\r\n  TRACK 01 MODE{mode}/2352\r\n    INDEX 01 00:00:00\r\n";

    /// <summary>Writes the cue sheet of a CD copy whose data sectors are in this mode (1 or 2; PS2 CDs are mode 2).</summary>
    public void WriteCue(int mode) => DiskFlush.WriteAllText(Cue, CueText(mode));

    /// <summary>The name of a copy that matches Redump: Redump's own, such as "Need for Speed - ProStreet (Europe, Australia)".</summary>
    public static string NameFor(RedumpGame game) => SafeName(game.Name);

    /// <summary>The name of any other copy: the game's title and disc ID, such as "Need for Speed ProStreet [SLES-55002]".</summary>
    public static string NameFor(string? title, DiscId? discId)
    {
        var name = string.IsNullOrWhiteSpace(title) ? "Unknown game" : title.Trim();
        return SafeName(discId is { } id ? $"{name} [{id.Canonical}]" : name);
    }

    /// <summary>Files named <paramref name="name"/> in the folder, or "name (2)" and so on when that name is taken by any of them.</summary>
    public static DiscBackupFiles Unused(string folder, string name, bool isCd = false)
    {
        var files = new DiscBackupFiles(folder, name, isCd);
        for (var n = 2; Taken(files); n++)
        {
            files = new DiscBackupFiles(folder, $"{name} ({n})", isCd);
        }

        return files;
    }

    // A name is taken by the files of a DVD copy or a CD copy.
    private static bool Taken(DiscBackupFiles files) =>
        (files with { IsCd = false }).All.Concat((files with { IsCd = true }).All).Any(File.Exists);

    /// <summary>
    /// Gives every file that exists a new name, such as Redump's once a copy matches. The name is made unique first.
    /// Returns the files under their new name. When one can't be renamed, those that were get their old names back and it throws, so
    /// a copy is never left in two names.
    /// </summary>
    public DiscBackupFiles RenameTo(string name)
    {
        if (string.Equals(name, Name, StringComparison.OrdinalIgnoreCase))
        {
            return this;
        }

        var target = Unused(Folder, name, IsCd);
        var mode = IsCd && File.Exists(Cue) ? File.ReadAllText(Cue).Contains("MODE1/", StringComparison.Ordinal) ? 1 : 2 : 0;
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var (from, to) in All.Zip(target.All))
            {
                if (File.Exists(from))
                {
                    File.Move(from, to);
                    moved.Add((from, to));
                }
            }

            // The cue names its .bin: write it again for the new name.
            if (mode != 0)
            {
                target.WriteCue(mode);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in Enumerable.Reverse(moved))
            {
                try
                {
                    File.Move(to, from);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    // The other files still get theirs back.
                }
            }

            throw;
        }

        return target;
    }

    /// <summary>
    /// A name Windows accepts for a file: no \ / : * ? " &lt; &gt; | or control characters (each becomes a space, or ' for "),
    /// no trailing dots or spaces, not a device name such as CON, and at most 120 characters.
    /// </summary>
    public static string SafeName(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            text.Append(c switch
            {
                '"' => '\'',
                '\\' or '/' or ':' or '*' or '?' or '<' or '>' or '|' => ' ',
                _ when char.IsControl(c) => ' ',
                _ => c,
            });
        }

        var safe = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (safe.Length > 120)
        {
            safe = safe[..120];
        }

        safe = safe.TrimEnd('.', ' ');
        if (safe.Length == 0)
        {
            return "Disc";
        }

        var stem = safe.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "COM1" or "COM2" or "COM3" or "COM4" or "COM5" or "COM6" or "COM7" or "COM8" or "COM9"
            or "LPT1" or "LPT2" or "LPT3" or "LPT4" or "LPT5" or "LPT6" or "LPT7" or "LPT8" or "LPT9"
            ? "_" + safe
            : safe;
    }
}
