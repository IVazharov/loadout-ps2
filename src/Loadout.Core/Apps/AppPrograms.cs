using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Drives;

namespace Loadout.Apps;

/// <summary>
/// A PS2 program found in a file, an archive or a folder (<see cref="Source"/>, its name), at <see cref="Path"/> in
/// it (empty for a bare ELF; <c>/</c> between folders), with the files that go with it to the PS2: every other file in
/// the folder that holds it, its folders too, by their paths from that folder, as the program sits at the top of the
/// app's folder, but for a text file whose name Loadout Bay can't write (<see cref="LeftOut"/>). <see cref="Asset"/> is
/// the release file it came from, when it came from GitHub.
/// </summary>
public sealed record AppProgram(string Source, string Path, byte[] Elf, IReadOnlyList<(string RelativePath, byte[] Content)> Files)
{
    /// <summary>The program's file name, which it keeps on the PS2.</summary>
    public string Name => Path.Length == 0 ? Source : Path[(Path.LastIndexOf('/') + 1)..];

    public string Sha256 { get; } = Convert.ToHexStringLower(SHA256.HashData(Elf));

    public int MoreFiles => Files.Count;

    /// <summary>The bytes of the files that go with the program.</summary>
    public long MoreBytes => Files.Sum(file => (long)file.Content.Length);

    /// <summary>Everything that goes to the PS2: the program and the files with it.</summary>
    public long Bytes => Elf.Length + MoreBytes;

    public LoaderAsset? Asset { get; init; }

    /// <summary>
    /// The readme or other text files beside the program left out of <see cref="Files"/>, by their paths from the app's
    /// folder, as Loadout Bay can't write their names (<see cref="AppPrograms.IsText"/>; the owner's rule): the PS2 never
    /// needs them, and the result says which.
    /// </summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>True when it came from a release file GitHub gives no SHA-256 for: only its size and that it is a PS2 program were checked.</summary>
    public bool Unchecked => Asset is { Sha256: null };
}

/// <summary>
/// What a folder on this PC holds for From a folder…: its name, its files and their bytes, and the PS2 programs at its
/// top, each with everything else in the folder; none read while it is <see cref="TooBig"/>.
/// </summary>
public sealed record AppFolder(string Name, int FileCount, long Bytes, IReadOnlyList<AppProgram> Programs)
{
    /// <summary>True for more files than an app has (<see cref="AppArchives.MaxFiles"/>) or more bytes than there is room for.</summary>
    public bool TooBig { get; init; }

    /// <summary>The room OPL's partition had when the folder was read, which <see cref="TooBig"/> was told by.</summary>
    public long Free { get; init; }
}

/// <summary>
/// Finds the PS2 programs in a file, an archive or a folder, each with the files that go with it: the folder holding
/// the chosen program goes along whole, its folders included, and nothing above it.
/// </summary>
public static class AppPrograms
{
    /// <summary>The most a folder of an app may hold, whatever room the PS2 has: it is read whole before it is sent.</summary>
    public const long MaxFolderBytes = 256L << 20;

    /// <summary>
    /// The PS2 programs in a file: the file itself when it is named <c>*.elf</c> and is one; for an archive, each
    /// <c>*.elf</c> in it that is a PS2 program, nearest its top first, with the folder that holds it. An archive Loadout
    /// can't open throws <see cref="AppArchiveException"/>; any other file holds none.
    /// </summary>
    public static IReadOnlyList<AppProgram> In(string source, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(bytes);
        if (AppArchives.IsProgram(source))
        {
            return IsProgram(bytes) ? [new AppProgram(source, string.Empty, bytes, [])] : [];
        }

        if (!AppArchives.IsArchive(source))
        {
            return [];
        }

        var files = AppArchives.Open(source, bytes);
        return [.. files
            .Where(file => AppArchives.IsProgram(file.Path) && IsProgram(file.Data))
            .OrderBy(file => file.Path.Count(c => c == '/'))
            .ThenBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => WithFiles(source, file.Path, file.Data, files.Select(other => (other.Path, other.Data))))];
    }

    /// <summary>
    /// The programs with each one listed once, by its SHA-256, in their order: of a program found loose and inside an
    /// archive, the one with more files beside it, else the loose one.
    /// </summary>
    public static IReadOnlyList<AppProgram> Distinct(IEnumerable<AppProgram> programs)
    {
        ArgumentNullException.ThrowIfNull(programs);
        var listed = programs.ToList();
        var kept = listed
            .GroupBy(program => program.Sha256, StringComparer.Ordinal)
            .Select(same => same.OrderByDescending(program => program.MoreFiles).ThenBy(program => program.Path.Length == 0 ? 0 : 1).First())
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. listed.Where(kept.Contains)];
    }

    /// <summary>
    /// A folder on this PC for From a folder…: its files and bytes, and when it isn't too big for an app (more than
    /// <see cref="AppArchives.MaxFiles"/> files, or more bytes than <paramref name="room"/> or <see cref="MaxFolderBytes"/>),
    /// the PS2 programs in it and in its folders (<c>*.elf</c>), nearest its top first, each with the folder that holds
    /// it, as an archive's (<see cref="In"/>), so an archive unpacked with Windows reads as the archive does. Hidden and
    /// system files and links are left out; a file it can't read throws <see cref="UnauthorizedAccessException"/> or
    /// <see cref="IOException"/>.
    /// </summary>
    public static AppFolder ReadFolder(string folder, long room)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var root = new DirectoryInfo(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder)));
        // Hidden and system files (desktop.ini, Thumbs.db) and links stay on the PC; a file or folder that can't be read
        // throws (UnauthorizedAccessException, IOException) rather than being left out unsaid.
        var files = root.EnumerateFiles("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
                IgnoreInaccessible = false,
            })
            .Take(AppArchives.MaxFiles + 1)
            .ToList();
        var bytes = files.Sum(file => file.Length);
        var name = root.Name;
        if (files.Count > AppArchives.MaxFiles || bytes > Math.Min(room, MaxFolderBytes))
        {
            return new AppFolder(name, files.Count, bytes, []) { TooBig = true, Free = room };
        }

        if (!files.Any(file => AppArchives.IsProgram(file.Name)))
        {
            return new AppFolder(name, files.Count, bytes, []) { Free = room };
        }

        var all = files.Select(file => (Path: System.IO.Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/'), Data: File.ReadAllBytes(file.FullName))).ToList();
        return new AppFolder(name, files.Count, bytes, [.. all
            .Where(file => AppArchives.IsProgram(file.Path) && IsProgram(file.Data))
            .OrderBy(file => file.Path.Count(c => c == '/'))
            .ThenBy(file => file.Path, StringComparer.Ordinal)
            .Select(found => WithFiles(name, found.Path, found.Data, all))])
        {
            Free = room,
        };
    }

    /// <summary>
    /// The first name Loadout Bay can't write among those written on the PS2: the program's, under the name it is written
    /// (<paramref name="elfName"/>, its own name when not given, as a GitHub project's copy keeps it), and its files' (a
    /// file's path, from the app's folder): a character other than letters, digits, spaces and <c>_ . - + ( )</c>, or a
    /// name longer than it writes; null when it can write them all.
    /// </summary>
    public static string? Unwritable(AppProgram program, string? elfName = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        return new[] { elfName ?? program.Name }.Concat(program.Files.Select(file => file.RelativePath)).FirstOrDefault(path => !CanWrite(path));
    }

    /// <summary>
    /// The name a program from this PC (a file, an archive's or a folder's) is written under in a new folder:
    /// <see cref="AppInstaller.DefaultElfName"/>, as Add from a file always wrote it, or its own name when a file named
    /// so comes with it. In place of an app, it takes that app's program's name (<see cref="AppInstaller.ElfNameFor"/>).
    /// </summary>
    public static string NameOnPs2(AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return program.Files.Any(file => file.RelativePath.Equals(AppInstaller.DefaultElfName, StringComparison.OrdinalIgnoreCase))
            ? program.Name
            : AppInstaller.DefaultElfName;
    }

    /// <summary>
    /// True for a readme or other text file, by its name: <c>.txt</c>, <c>.md</c>, <c>.pdf</c>, <c>.html</c> or
    /// <c>.htm</c>. Such a file whose name Loadout Bay can't write is left out of an app (<see cref="AppProgram.LeftOut"/>).
    /// </summary>
    public static bool IsText(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return System.IO.Path.GetExtension(path).ToUpperInvariant() is ".TXT" or ".MD" or ".PDF" or ".HTML" or ".HTM";
    }

    private static bool IsProgram(byte[] bytes) => bytes.Length <= AppReleases.MaxElfBytes && PsElf.IsPs2Elf(bytes);

    // A program with the files that go with it, a text file whose name Loadout Bay can't write left out and named.
    private static AppProgram WithFiles(string source, string path, byte[] elf, IEnumerable<(string Path, byte[] Data)> files)
    {
        var beside = Beside(path, files);
        static bool Out(string file) => IsText(file) && !CanWrite(file);
        return new AppProgram(source, path, elf, [.. beside.Where(file => !Out(file.RelativePath))])
        {
            LeftOut = [.. beside.Select(file => file.RelativePath).Where(Out)],
        };
    }

    // Each name of the path is one Loadout Bay writes, the file's own no longer than it writes.
    private static bool CanWrite(string path) =>
        path.Split('/') is var parts && parts.All(BayWire.IsPathName) && parts[^1].Length <= BayWire.PathWriteNameMaxBytes;

    // Every other file in the folder that holds the program, by its path from there: the folder's own title.cfg and
    // loadout.cfg are Loadout's to write, and an empty file has nothing to write.
    private static List<(string RelativePath, byte[] Content)> Beside(string program, IEnumerable<(string Path, byte[] Data)> files)
    {
        var slash = program.LastIndexOf('/');
        var folder = slash < 0 ? string.Empty : program[..(slash + 1)];
        return [.. files
            .Where(file => file.Path != program && file.Path.StartsWith(folder, StringComparison.Ordinal) && file.Data.Length > 0)
            .Select(file => (file.Path[folder.Length..], file.Data))
            .Where(file => !file.Item1.Equals(AppTitleConfig.FileName, StringComparison.OrdinalIgnoreCase) && !file.Item1.Equals(AppFollow.FileName, StringComparison.OrdinalIgnoreCase))];
    }
}
