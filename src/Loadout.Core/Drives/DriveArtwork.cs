using Loadout.Artwork;
using Loadout.Bay;

namespace Loadout.Drives;

/// <summary>
/// Copies cached artwork into a drive's <c>ART\</c> folder, as the Artwork page sends it to the PS2: the files the drive
/// lacks (<see cref="BayArtwork.Plan"/>), or every one when the user asks to replace what is there. Each file is written
/// as <c>.part</c> past Windows' cache and only then given its name, so a file the drive had is whole until the new one
/// takes its place.
/// </summary>
public static class DriveArtwork
{
    /// <summary>The artwork folder OPL and NHDDL read.</summary>
    public const string Folder = "ART";

    public static ArtworkSendResult Copy(
        string root,
        IReadOnlyList<ArtworkGame> games,
        ArtworkCache cache,
        bool replaceExisting,
        IProgress<ArtworkSendProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(cache);
        var folder = Path.Combine(root, Folder);
        var onDrive = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file)).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = BayArtwork.Plan(games, cache, onDrive, replaceExisting);
        var sent = new List<ArtworkFile>();
        var failed = new List<ArtworkSendFailure>();
        long done = 0;
        if (plan.ToSend.Count > 0)
        {
            Directory.CreateDirectory(folder);
        }

        for (var i = 0; i < plan.ToSend.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = plan.ToSend[i];
            progress?.Report(new ArtworkSendProgress(i, plan.ToSend.Count, done, plan.Bytes, file.RemoteName));
            var path = Path.Combine(folder, file.RemoteName);
            try
            {
                DriveFileWriter.WriteAll(path + ".part", file.Cached.Content);
                File.Move(path + ".part", path, overwrite: true);
                sent.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    File.Delete(path + ".part");
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    // A .part file no loader reads; the next copy writes over it.
                }

                failed.Add(new ArtworkSendFailure(file, ex.Message.TrimEnd()));
            }

            done += file.Cached.Content.Length;
        }

        progress?.Report(new ArtworkSendProgress(plan.ToSend.Count, plan.ToSend.Count, done, plan.Bytes, string.Empty));
        return new ArtworkSendResult(sent, failed, plan);
    }
}
