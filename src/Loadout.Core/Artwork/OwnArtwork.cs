using System.Globalization;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Artwork;

/// <summary>
/// The pictures a person chose for their games' artwork, made by <see cref="OwnPicture"/>, by disc ID. They lie in a folder of their own, so that
/// nothing that looks after the downloaded ones touches them, and a downloaded one stays beneath for the way back. <see cref="ArtworkCache"/> looks
/// here first, and with it everybody who shows, sends or installs a game's artwork.
/// </summary>
public sealed class OwnArtwork
{
    private const string TakenAwayName = "taken-away.txt";

    private readonly string _root;

    public OwnArtwork(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("A folder is required.", nameof(root));
        }

        _root = root;
    }

    /// <summary>The folder, which is made with the first picture.</summary>
    public string Root => _root;

    /// <summary>Whether there is one, also while another program has it open.</summary>
    public bool Has(DiscId discId, OplArtKind kind) => File.Exists(PathOf(discId, kind));

    /// <summary>
    /// A person's own picture; null for none, and for one that can't be read: <paramref name="held"/> is then true while another program has it open,
    /// which passes, and false for a file that is no picture any more.
    /// </summary>
    public CachedArtwork? Read(DiscId discId, OplArtKind kind, out bool held)
    {
        held = false;
        var path = PathOf(discId, kind);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var content = new byte[Math.Min(file.Length, ArtworkImages.MaxBytes + 1)];
            file.ReadExactly(content);

            // One of a single colour is a person's choice; that check is for what is downloaded.
            return IsPicture(content) ? Artwork(discId, kind, path, content) : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            held = true;
            return null;
        }
    }

    /// <summary>
    /// Keeps <paramref name="png"/> as this kind, in place of an earlier one: written beside it and on the disk before it takes its name, so that a full
    /// disk or a power cut leaves the earlier one.
    /// </summary>
    /// <exception cref="IOException">It couldn't be written; the earlier one is there as before.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public CachedArtwork Keep(DiscId discId, OplArtKind kind, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (!IsPicture(png))
        {
            throw new ArgumentException("That isn't a PNG picture.", nameof(png));
        }

        var path = PathOf(discId, kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Another PS2 or drive may have the earlier one still, and this one may be taken away before it is seen there.
        NoteTakenAway(discId, kind);
        var part = path + ".part";
        try
        {
            using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(png);
                file.Flush(flushToDisk: true);
            }

            PutInPlace.Move(part, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception stuck) when (stuck is IOException or UnauthorizedAccessException)
            {
                // Nothing reads it; the next picture of this kind is written over it.
            }

            throw;
        }

        return Artwork(discId, kind, path, png);
    }

    /// <summary>
    /// Deletes a person's own picture here, so that the downloaded one shows again, if there is one. Its size is remembered: a PS2 or a drive that has
    /// it still is told from one with another picture (<see cref="WasTakenAway"/>).
    /// </summary>
    /// <exception cref="IOException">Another program has it open; it is still there.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public void TakeAway(DiscId discId, OplArtKind kind)
    {
        if (Has(discId, kind))
        {
            NoteTakenAway(discId, kind);
            File.Delete(PathOf(discId, kind));
        }
    }

    /// <summary>Whether a file of <paramref name="size"/> bytes on a PS2 or a drive is an own picture sent from here that is no longer this game's.</summary>
    public bool WasTakenAway(DiscId discId, OplArtKind kind, long size) => TakenAway(discId).Contains((kind, size));

    private void NoteTakenAway(DiscId discId, OplArtKind kind)
    {
        try
        {
            var file = new FileInfo(PathOf(discId, kind));
            if (file.Exists && !WasTakenAway(discId, kind, file.Length))
            {
                File.AppendAllText(NotesOf(discId), string.Create(CultureInfo.InvariantCulture, $"{kind} {file.Length}\n"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the note such a file stays on a PS2 that was off, until its artwork is replaced there.
        }
    }

    private HashSet<(OplArtKind Kind, long Size)> TakenAway(DiscId discId)
    {
        try
        {
            var notes = NotesOf(discId);
            return !File.Exists(notes) ? [] :
                [.. File.ReadAllLines(notes).Select(line => line.Split(' ')).Where(parts => parts.Length == 2)
                    .Select(parts => (Kind: Enum.TryParse<OplArtKind>(parts[0], out var kind) ? kind : (OplArtKind?)null, Size: long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0))
                    .Where(note => note is { Kind: not null, Size: > 0 }).Select(note => (note.Kind!.Value, note.Size))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsPicture(byte[] content) =>
        ArtworkImages.Inspect(content) is { Status: ArtworkInspectionStatus.Valid or ArtworkInspectionStatus.Blank, Format: ArtworkFormat.Png };

    private CachedArtwork Artwork(DiscId discId, OplArtKind kind, string path, byte[] content) =>
        new(discId.Canonical, kind, Path.GetFileName(path), Path.GetRelativePath(_root, path).Replace(Path.DirectorySeparatorChar, '/'), path, ArtworkFormat.Png, content) { IsOwn = true };

    private string PathOf(DiscId discId, OplArtKind kind) => Path.Combine(_root, discId.OplFileStem, OplArtNames.FileName(discId, kind, ArtworkFormat.Png));

    private string NotesOf(DiscId discId) => Path.Combine(_root, discId.OplFileStem, TakenAwayName);
}
