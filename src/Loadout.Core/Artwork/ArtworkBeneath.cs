using Loadout.Bay;
using Loadout.Core;

namespace Loadout.Artwork;

/// <summary>
/// The pictures a PS2 or a drive has and this PC doesn't: a Connect reads covers alone, so every background, disc and screenshot somebody put there
/// with another program is one. Each is kept on this PC, beneath the person's own as a downloaded one is, before anything goes over it, so that Take my
/// picture away can put it back.
/// </summary>
internal static class ArtworkBeneath
{
    /// <summary>
    /// Keeps the files of <see cref="ArtworkPlan.ToKeep"/>, each given by <paramref name="read"/>. What it returns are the pictures that must not be
    /// sent, with the reason: the one there couldn't be read, or not be kept. <paramref name="there"/> is the PS2 or the drive in a sentence.
    /// </summary>
    public static async Task<IReadOnlyDictionary<(DiscId, OplArtKind), ArtworkStays>> KeepAsync(ArtworkPlan plan, ArtworkCache cache, string there, Func<string, Task<byte[]>> read)
    {
        var stays = new Dictionary<(DiscId, OplArtKind), ArtworkStays>();
        foreach (var old in plan.ToKeep)
        {
            if (await KeepAsync(old.Game.DiscId, old.Kind, old.RemoteNames, cache, read).ConfigureAwait(false) is { } why)
            {
                stays[(old.Game.DiscId, old.Kind)] = new ArtworkStays(OwnPictureTexts.NotKeptFirst(there, why.IsForLogs ? string.Empty : why.Text), OwnPictureTexts.NotKeptFirst(there, why.Text));
            }
        }

        return stays;
    }

    /// <summary>
    /// Keeps what <paramref name="onPs2"/> names of these kinds of a game's artwork, for the person to see what it has now: a PNG or else a JPG, as a
    /// Connect takes covers, and never one of the person's own, sent from here. Null, or why one of them couldn't be had.
    /// </summary>
    public static async Task<string?> FindAsync(
        DiscId disc, IReadOnlyList<OplArtKind> kinds, ArtworkCache cache, IReadOnlyDictionary<string, long> onPs2, Func<string, Task<byte[]>> read)
    {
        string? why = null;
        foreach (var kind in kinds)
        {
            var mine = cache.Own.Read(disc, kind, out var held)?.Content.Length;
            if (!held)
            {
                var theirs = NamesOf(disc, kind).Where(name => onPs2.TryGetValue(name, out var size) && size != mine && IsSomebodys(cache.Own, disc, kind, size));
                var not = await KeepAsync(disc, kind, theirs, cache, read).ConfigureAwait(false);
                why ??= not?.Text;
            }
        }

        return why;
    }

    /// <summary>The names OPL looks for a kind of a game's artwork by: a PNG's, then a JPG's, which a disc never is.</summary>
    public static IEnumerable<string> NamesOf(DiscId disc, OplArtKind kind)
    {
        IEnumerable<string> names = OplArtNames.UploadFileNames(disc, kind, ArtworkFormat.Png);
        return kind == OplArtKind.Icon ? names : names.Concat(OplArtNames.UploadFileNames(disc, kind, ArtworkFormat.Jpeg));
    }

    /// <summary>
    /// Whether a file of <paramref name="size"/> bytes there may be somebody's own work: no picture sent from here and replaced or taken away since, and
    /// not far larger than any that OPL shows.
    /// </summary>
    public static bool IsSomebodys(OwnArtwork own, DiscId disc, OplArtKind kind, long size) => size <= ArtworkImages.MaxTheirBytes && !own.WasTakenAway(disc, kind, size);

    // The first of the files that is a picture; one that is none is nothing to lose. On this PC's disk before anything goes over it there.
    private static async Task<Reason?> KeepAsync(DiscId disc, OplArtKind kind, IEnumerable<string> names, ArtworkCache cache, Func<string, Task<byte[]>> read)
    {
        try
        {
            foreach (var name in names)
            {
                if (cache.Store(disc, kind, await read(name).ConfigureAwait(false), theirs: true).Status == ArtworkInspectionStatus.Valid)
                {
                    return null;
                }
            }

            return null;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new Reason(ex.Message, IsForLogs: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OwnPictureTexts.IsFull(ex) ? new Reason(OwnPictureTexts.NoRoomIn(cache.Root), IsForLogs: false) : new Reason(ex.Message, IsForLogs: true);
        }
    }

    // A driver's or Windows' own words are for the Logs page.
    private sealed record Reason(string Text, bool IsForLogs);
}

/// <summary>
/// Why an own picture isn't sent: the one there stays, as it couldn't be kept on this PC first. <paramref name="Told"/> is for a person,
/// <paramref name="Whole"/> for the Logs page, with the driver's or Windows' own words.
/// </summary>
internal sealed record ArtworkStays(string Told, string Whole)
{
    public ArtworkSendFailure Of(ArtworkFile file) => new(file, Whole) { StaysFirst = Told };
}
