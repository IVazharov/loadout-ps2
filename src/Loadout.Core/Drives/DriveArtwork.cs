using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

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
        DriveTarget drive,
        IReadOnlyList<ArtworkGame> games,
        ArtworkCache cache,
        bool replaceExisting,
        IProgress<ArtworkSendProgress>? progress,
        CancellationToken cancellationToken,
        OplArtKind? only = null)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(cache);
        var root = drive.Root;
        cache = cache.For(drive);
        var folder = Path.Combine(root, Folder);
        var plan = BayArtwork.Plan(games, cache, List(root), replaceExisting, only);
        var stays = KeepFirst(root, plan, cache);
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
            if (stays.TryGetValue((file.Game.DiscId, file.Cached.Kind), out var why))
            {
                failed.Add(why.Of(file));
                done += file.Cached.Content.Length;
                continue;
            }

            progress?.Report(new ArtworkSendProgress(i, plan.ToSend.Count, done, plan.Bytes, file.RemoteName));
            var path = Path.Combine(folder, file.RemoteName);
            try
            {
                DriveFileWriter.WriteAll(path + ".part", file.Cached.Content);
                PutInPlace.Move(path + ".part", path);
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

                failed.Add(new ArtworkSendFailure(file, ex.Message.TrimEnd()) { NoRoom = OwnPictureTexts.IsFull(ex) });
            }

            done += file.Cached.Content.Length;
        }

        var stay = new List<string>();
        var away = new HashSet<(DiscId, OplArtKind)>();
        foreach (var gone in plan.ToTakeAway)
        {
            try
            {
                File.Delete(Path.Combine(folder, gone.RemoteName));
                away.Add((gone.Game.DiscId, gone.Kind));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stay.Add(gone.RemoteName + " wasn't deleted. " + ex.Message.TrimEnd());
            }
        }

        progress?.Report(new ArtworkSendProgress(plan.ToSend.Count, plan.ToSend.Count, done, plan.Bytes, string.Empty));
        return new ArtworkSendResult(sent, failed, plan) { TakenAway = away.Count, NotTakenAway = stay };
    }

    /// <summary>How many pictures on the drive a copy of these games' artwork that replaces what is there would write over, for the question before it.</summary>
    public static int CountReplaced(DriveTarget drive, IReadOnlyList<ArtworkGame> games, ArtworkCache cache)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(cache);
        return BayArtwork.Plan(games, cache.For(drive), List(drive.Root), replaceExisting: true).Replaces;
    }

    /// <summary>As <see cref="BayArtwork.ReadKindsAsync"/>, from the drive's artwork folder.</summary>
    public static string? ReadKinds(DriveTarget drive, DiscId disc, IReadOnlyList<OplArtKind> kinds, ArtworkCache cache)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(cache);
        return ArtworkBeneath.FindAsync(disc, kinds, cache.For(drive), List(drive.Root), Reads(drive.Root)).GetAwaiter().GetResult();
    }

    /// <summary>What an own picture goes over and only the drive has, on this PC first (<see cref="ArtworkBeneath.KeepAsync"/>).</summary>
    internal static IReadOnlyDictionary<(DiscId, OplArtKind), ArtworkStays> KeepFirst(string root, ArtworkPlan plan, ArtworkCache cache) =>
        ArtworkBeneath.KeepAsync(plan, cache, "the drive", Reads(root)).GetAwaiter().GetResult();

    // At once, on the thread that asks.
    private static Func<string, Task<byte[]>> Reads(string root) => name => Task.FromResult(File.ReadAllBytes(Path.Combine(root, Folder, name)));

    /// <summary>What is in the drive's artwork folder, each file with its size; nothing without the folder.</summary>
    internal static Dictionary<string, long> List(string root)
    {
        var folder = new DirectoryInfo(Path.Combine(root, Folder));
        return (folder.Exists ? folder.EnumerateFiles() : []).ToDictionary(file => file.Name, file => file.Length, StringComparer.OrdinalIgnoreCase);
    }
}
