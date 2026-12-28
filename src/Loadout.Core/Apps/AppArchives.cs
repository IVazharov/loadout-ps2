using System.IO.Compression;
using Loadout.Archives;

namespace Loadout.Apps;

/// <summary>A file in an archive: its path inside it, with <c>/</c> between folders, and its bytes.</summary>
public sealed record ArchiveFile(string Path, byte[] Data);

/// <summary>
/// An archive Loadout can't open: damaged, encrypted, of a kind it doesn't unpack, with a path that would leave the
/// folder it is unpacked into, or holding more than an app does.
/// </summary>
public sealed class AppArchiveException : Exception
{
    public AppArchiveException()
    {
    }

    public AppArchiveException(string message)
        : base(message)
    {
    }

    public AppArchiveException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The files Loadout takes an app from: a PS2 program (<c>.elf</c>), or an archive holding one. One list of the
/// archives it opens (<see cref="Extensions"/>: zip and 7z, what PS2 homebrew on GitHub ships) feeds the file dialog,
/// the release files it looks in and the texts, so they can't drift apart. Both are opened by Loadout's own readers.
/// </summary>
public static class AppArchives
{
    /// <summary>A PS2 program's extension, in any case.</summary>
    public const string ProgramExtension = ".elf";

    /// <summary>The most files an archive, or an app's folder, may hold.</summary>
    public const int MaxFiles = 1000;

    /// <summary>The most an archive may unpack to, as Loadout's 7z reader allows.</summary>
    public const int MaxUnpackedBytes = SevenZipArchive.MaxUnpackedBytes;

    private static ReadOnlySpan<byte> SevenZipSignature => [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    /// <summary>The archives Loadout opens, by extension, in any case.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".zip", ".7z"];

    // Archives common on forums that Loadout doesn't unpack.
    private static IReadOnlyList<string> OtherExtensions { get; } = [".rar", ".tar", ".gz", ".tgz", ".xz", ".bz2"];

    /// <summary>A file dialog's patterns for a PS2 program and the archives: <c>*.elf;*.zip;*.7z</c>.</summary>
    public static string FileTypes => string.Join(';', new[] { ProgramExtension }.Concat(Extensions).Select(extension => "*" + extension));

    /// <summary>
    /// The file dialog's filter for From a file…: PS2 programs and the archives Loadout opens, and every file, so a .rar
    /// is seen and refused with a reason (<see cref="IsOtherArchive"/>).
    /// </summary>
    public static string FileFilter => "PS2 programs and archives (" + FileTypes + ")|" + FileTypes + "|All files (*.*)|*.*";

    /// <summary>True for a file named as a PS2 program, <c>*.elf</c> in any case.</summary>
    public static bool IsProgram(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.EndsWith(ProgramExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for a file named as an archive Loadout doesn't open (<c>.rar</c>, <c>.tar</c>, <c>.gz</c>, <c>.tgz</c>,
    /// <c>.xz</c>, <c>.bz2</c>), which From a file… refuses with a way round: unpack it, then add its folder.
    /// </summary>
    public static bool IsOtherArchive(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return OtherExtensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for a file named as an archive Loadout opens.</summary>
    public static bool IsArchive(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Extensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The files in an archive, its folders left out, by what the bytes are (a zip or a 7z), whatever its name says
    /// (<paramref name="name"/> names it in a refusal). It can't be opened (<see cref="AppArchiveException"/>) when it is
    /// damaged or encrypted, of another kind, has a path that would leave the folder it is unpacked into (<c>..</c>, a
    /// root, a drive), two files of one name, more than <see cref="MaxFiles"/> files or more than
    /// <see cref="MaxUnpackedBytes"/> unpacked, which is refused before it is unpacked.
    /// </summary>
    public static IReadOnlyList<ArchiveFile> Open(string name, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(bytes);
        var files = bytes.AsSpan().StartsWith(SevenZipSignature) ? From7z(name, bytes)
            : bytes.AsSpan().StartsWith("PK\u0003\u0004"u8) || bytes.AsSpan().StartsWith("PK\u0005\u0006"u8) ? FromZip(name, bytes)
            : throw new AppArchiveException(name + " isn't a zip or a 7z archive.");
        if (files.Count > MaxFiles)
        {
            throw new AppArchiveException(name + " holds more than " + MaxFiles + " files.");
        }

        if (files.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new AppArchiveException(name + " holds " + twice.Key + " twice.");
        }

        return files;
    }

    private static List<ArchiveFile> From7z(string name, byte[] bytes)
    {
        try
        {
            // The reader refuses a path that would leave its folder, and more than 64 MB unpacked.
            return [.. SevenZipArchive.Read(bytes).Where(entry => !entry.IsDirectory).Select(entry => new ArchiveFile(entry.Name, entry.Data))];
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw new AppArchiveException(name + " couldn't be unpacked: " + ex.Message, ex);
        }
    }

    private static List<ArchiveFile> FromZip(string name, byte[] bytes)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(entry => !entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\')).ToList();
            if (entries.Count > MaxFiles)
            {
                throw new AppArchiveException(name + " holds more than " + MaxFiles + " files.");
            }

            if (entries.Sum(entry => entry.Length) > MaxUnpackedBytes)
            {
                throw new AppArchiveException(name + " unpacks to more than " + (MaxUnpackedBytes >> 20) + " MB.");
            }

            var files = new List<ArchiveFile>(entries.Count);
            foreach (var entry in entries)
            {
                var path = SafePath(name, entry.FullName);
                if (entry.IsEncrypted)
                {
                    throw new AppArchiveException(name + " is encrypted.");
                }

                files.Add(new ArchiveFile(path, Unpack(name, entry)));
            }

            return files;
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
        {
            throw new AppArchiveException(name + " couldn't be unpacked: " + ex.Message, ex);
        }
    }

    // An entry's bytes, never more than it says it holds, so a zip that lies about its sizes can't unpack to more.
    private static byte[] Unpack(string name, ZipArchiveEntry entry)
    {
        var data = new byte[entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(data);
        if (stream.ReadByte() >= 0)
        {
            throw new AppArchiveException(name + " holds " + entry.FullName + " larger than it says.");
        }

        return data;
    }

    // A path that stays in the folder the archive is unpacked into: no root, drive, empty part, "." or "..".
    private static string SafePath(string name, string fullName)
    {
        var path = fullName.Replace('\\', '/');
        var parts = path.Split('/');
        if (path.Length == 0 || parts.Any(part => part.Length == 0 || part is "." or ".." || part.Contains(':', StringComparison.Ordinal)))
        {
            throw new AppArchiveException(name + " has a file whose path leaves its folder: " + path + ".");
        }

        return path;
    }
}
