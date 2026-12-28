using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.Artwork;

public sealed record CachedArtwork(
    string CanonicalDiscId,
    OplArtKind Kind,
    string RemoteFileName,
    string RelativePath,
    string FullPath,
    ArtworkFormat Format,
    byte[] Content)
{
    /// <summary>True for a picture the person chose themselves (<see cref="OwnArtwork"/>).</summary>
    public bool IsOwn { get; init; }
}

public sealed record CacheStoreResult(ArtworkInspectionStatus Status, CachedArtwork? Artwork, bool KeptExisting);

/// <summary>
/// Local artwork files: the downloaded ones, and before them the person's own (<see cref="Own"/>). A rejected download does not replace a file that
/// already validated, and none ever replaces an own one.
/// </summary>
public sealed class ArtworkCache
{
    private const string NotOnlineName = "not-online.txt";

    // The folder, in this one, of what a PS2 had whose Loadout Bay gives no ID; no key is written so.
    private static readonly string NoId = Path.Combine("ps2", "no-id");

    private readonly string _root;

    // What one PS2 or drive had beneath the person's own pictures, in the folder _of (For); null for that folder itself.
    private readonly ArtworkCache? _theirs;
    private readonly string? _of;
    private readonly bool _hasKey;

    /// <param name="root">The folder of the downloaded files.</param>
    /// <param name="own">The folder of the person's own pictures; a folder in <paramref name="root"/> where none is given.</param>
    public ArtworkCache(string root, string? own = null)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("A cache directory is required.", nameof(root));
        }

        _root = root;
        Directory.CreateDirectory(_root);
        Own = new OwnArtwork(own ?? Path.Combine(root, "own"));
        (_of, _theirs) = (NoId, new ArtworkCache(Path.Combine(root, NoId), Own));
    }

    // The pictures of one PS2's or drive's: the folder is made with the first.
    private ArtworkCache(string root, OwnArtwork own) => (_root, Own) = (root, own);

    private ArtworkCache(ArtworkCache all, string of, bool hasKey)
        : this(all._root, all.Own) => (_theirs, _of, _hasKey) = (new ArtworkCache(Path.Combine(all._root, of), all.Own), of, hasKey);

    /// <summary>
    /// The same for the PS2 with this key: what that one had beneath the person's own pictures is kept for it alone, as another PS2 may have had others, and
    /// goes back to it alone (<see cref="Beneath"/>). Without a key it lies with the downloaded ones, or beside them where this PC has another picture there:
    /// every PS2 that has none of its own by then gets it back, as Loadout Bay may give an ID since.
    /// </summary>
    public ArtworkCache For(string? consoleKey) =>
        !string.IsNullOrEmpty(consoleKey) && consoleKey.All(char.IsAsciiLetterOrDigit) ? At(Path.Combine("ps2", consoleKey), hasKey: true) : At(NoId, hasKey: false);

    /// <summary>The same for a drive, told by its volume: what it had goes back to it alone where this PC had another picture there.</summary>
    internal ArtworkCache For(DriveTarget drive) => At(
        Path.Combine(
            "drives",
            drive.Kind == DriveKind.Simulated
                ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(drive.Key.ToUpperInvariant())))[..16]
                : drive.VolumeSerial.ToString("X8", CultureInfo.InvariantCulture)),
        hasKey: false);

    private ArtworkCache At(string of, bool hasKey) => string.Equals(of, _of, StringComparison.OrdinalIgnoreCase) ? this : new ArtworkCache(this, of, hasKey);

    public string Root => _root;

    /// <summary>The person's own pictures, which come before the downloaded ones.</summary>
    public OwnArtwork Own { get; }

    /// <summary>
    /// Cover file for a disc, or the icon file when the cover is missing.
    /// Null when neither file is cached. Callers must not invent a picture.
    /// </summary>
    public string? CoverOrIconPath(string? discId)
    {
        if (!DiscId.TryParse(discId, out var parsed))
        {
            return null;
        }

        var cover = TryGet(parsed, OplArtKind.Cover);
        if (!string.IsNullOrWhiteSpace(cover?.FullPath))
        {
            return cover.FullPath;
        }

        var icon = TryGet(parsed, OplArtKind.Icon);
        return string.IsNullOrWhiteSpace(icon?.FullPath) ? null : icon.FullPath;
    }

    /// <summary>
    /// What this PC has of a kind: the person's own picture, else the downloaded one. While another program has the own one open it is neither: the
    /// downloaded one must not go to the PS2 in its place.
    /// </summary>
    public CachedArtwork? TryGet(DiscId discId, OplArtKind kind)
    {
        if (!Own.Has(discId, kind))
        {
            return Downloaded(discId, kind);
        }

        return Own.Read(discId, kind, out var held) ?? (held ? null : Downloaded(discId, kind));
    }

    /// <summary>The downloaded file alone, or the one found on the PS2 or a drive, which an own picture may hide.</summary>
    public CachedArtwork? Downloaded(DiscId discId, OplArtKind kind) => Stored(discId, kind) ?? _theirs?.Stored(discId, kind);

    /// <summary>
    /// What goes where an own picture was that is taken away: the one this PS2 or drive had there before (<see cref="For(string?)"/>), else the downloaded one.
    /// </summary>
    public CachedArtwork? Beneath(DiscId discId, OplArtKind kind) =>
        _theirs?.Stored(discId, kind) ?? (_hasKey ? For((string?)null)._theirs!.Stored(discId, kind) : null) ?? Stored(discId, kind);

    /// <summary>
    /// Whether a picture of <paramref name="size"/> bytes there needn't be copied to this PC before an own one goes over it. Only that very one counts:
    /// what this PC has of the game may be the website's, or another PS2's or drive's.
    /// </summary>
    internal bool HasCopyOf(DiscId discId, OplArtKind kind, long size) =>
        Stored(discId, kind)?.Content.Length == size || _theirs?.Stored(discId, kind)?.Content.Length == size;

    private CachedArtwork? Stored(DiscId discId, OplArtKind kind)
    {
        CachedArtwork? newest = null;
        CachedArtwork? currentLoaderShot = null;
        foreach (var format in new[] { ArtworkFormat.Png, ArtworkFormat.Jpeg })
        {
            if (kind == OplArtKind.Icon && format != ArtworkFormat.Png)
            {
                continue;
            }

            IReadOnlyList<string> names;
            try
            {
                names = OplArtNames.LookupFileNames(discId, kind, format);
            }
            catch (ArgumentException)
            {
                continue;
            }

            foreach (var remoteName in names)
            {
                var relative = Relative(discId, remoteName);
                var full = Full(relative);
                if (!File.Exists(full))
                {
                    continue;
                }

                byte[] bytes;
                ArtworkInspection inspection;
                try
                {
                    bytes = File.ReadAllBytes(full);
                    inspection = ArtworkImages.Inspect(bytes, ArtworkImages.MaxTheirBytes);
                }
                catch (Exception ex) when (ex is IOException
                    or InvalidDataException
                    or ArgumentException
                    or InvalidOperationException
                    or FormatException
                    or NotSupportedException)
                {
                    continue;
                }

                // One of a single colour is somebody's own: Store takes none from the website.
                if (inspection.Status is not (ArtworkInspectionStatus.Valid or ArtworkInspectionStatus.Blank) || inspection.Format != format)
                {
                    continue;
                }

                var cached = new CachedArtwork(discId.Canonical, kind, remoteName, relative, full, format, bytes);
                if (remoteName.EndsWith("_SCR.png", StringComparison.Ordinal))
                {
                    currentLoaderShot = cached;
                }
                else if (newest is null || File.GetLastWriteTimeUtc(full) >= File.GetLastWriteTimeUtc(newest.FullPath))
                {
                    newest = cached;
                }
            }
        }

        return currentLoaderShot ?? newest;
    }

    /// <param name="theirs">
    /// For one that somebody put on the PS2 or a drive and that is nowhere else: a plain or a large one is kept too, and it is on the disk, not only in
    /// Windows' memory, once this returns.
    /// </param>
    public CacheStoreResult Store(DiscId discId, OplArtKind kind, ReadOnlySpan<byte> content, bool theirs = false)
    {
        if (theirs && _theirs is not null && (_hasKey || Stored(discId, kind) is not null))
        {
            return _theirs.Store(discId, kind, content, theirs);
        }

        var existing = Downloaded(discId, kind);
        var inspection = ArtworkImages.Inspect(content, theirs ? ArtworkImages.MaxTheirBytes : ArtworkImages.MaxBytes);
        if (!IsKept(inspection) || (kind == OplArtKind.Icon && inspection.Format != ArtworkFormat.Png))
        {
            return new CacheStoreResult(inspection.Status, existing, existing is not null);
        }

        var remoteName = OplArtNames.FileName(discId, kind, inspection.Format);
        var relative = Relative(discId, remoteName);
        var full = Full(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var partial = full + ".partial";
        using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            file.Write(content);
            file.Flush(flushToDisk: theirs);
        }

        var written = ArtworkImages.Inspect(File.ReadAllBytes(partial), ArtworkImages.MaxTheirBytes);
        if (!IsKept(written))
        {
            File.Delete(partial);
            return new CacheStoreResult(written.Status, existing, existing is not null);
        }

        File.Move(partial, full, overwrite: true);
        var stored = new CachedArtwork(
            discId.Canonical,
            kind,
            remoteName,
            relative,
            full,
            inspection.Format,
            content.ToArray());
        return new CacheStoreResult(ArtworkInspectionStatus.Valid, stored, false);

        bool IsKept(ArtworkInspection of) => of.IsCacheable || (theirs && of.Status == ArtworkInspectionStatus.Blank);
    }

    /// <summary>What this PC has of a disc's artwork, and what the website said it doesn't have.</summary>
    public DiscArtwork Of(DiscId discId)
    {
        var here = OplArtCatalog.Kinds.Where(kind => TryGet(discId, kind) is not null).ToList();
        var (day, none) = NotOnline(discId);
        return new DiscArtwork(here, [.. OplArtCatalog.Kinds.Where(kind => none.Contains(kind) && !here.Contains(kind))], day)
        {
            Own = [.. here.Where(kind => Own.Has(discId, kind))],
        };
    }

    /// <summary>
    /// Keeps, beside the disc's artwork, the kinds that aren't online by the website's own answer on <paramref name="day"/>. One that can't be
    /// written is only looked for again.
    /// </summary>
    public void KeepNotOnline(DiscId discId, IReadOnlyCollection<OplArtKind> kinds, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var file = Full(Relative(discId, NotOnlineName));
        try
        {
            if (kinds.Count == 0)
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }

                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + string.Join(' ', kinds));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // The file KeepNotOnline writes; nothing for none, and for one that says something else.
    private (DateOnly? Day, IReadOnlyList<OplArtKind> Kinds) NotOnline(DiscId discId)
    {
        try
        {
            var file = Full(Relative(discId, NotOnlineName));
            var parts = File.Exists(file) ? File.ReadAllText(file).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : [];
            return parts.Length > 1 && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? (day, [.. parts.Skip(1).Select(part => Enum.TryParse<OplArtKind>(part, out var kind) ? kind : (OplArtKind?)null).OfType<OplArtKind>()])
                : (null, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, []);
        }
    }

    /// <summary>Reads a file previously stored under this cache. Missing files return null.</summary>
    public byte[]? ReadRelative(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)
            || relativePath.Contains("..", StringComparison.Ordinal)
            || Path.IsPathRooted(relativePath)
            || relativePath.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            return null;
        }

        var full = Full(relativePath);
        if (!File.Exists(full))
        {
            return null;
        }

        try
        {
            return File.ReadAllBytes(full);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string Relative(DiscId discId, string remoteName)
        => discId.OplFileStem + "/" + remoteName;

    private string Full(string relative)
        => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
}
