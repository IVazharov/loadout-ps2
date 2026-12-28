using System.Globalization;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Files;
using Loadout.Images;

namespace Loadout.Bay;

/// <summary>
/// What the Install page's result says: its headline and its news under it, empty for none, whether it is amber, whether it has the button that
/// opens PS2 Setup's Memory cards tab, and after the news how to play (<see cref="Drives.InstallTarget.Finished"/>).
/// </summary>
public sealed record InstallSaid(string Headline, string Detail, bool Warns, bool OpensCards, string Play = "");

/// <summary>The Install page's header: what the queue holds, and how much the ready games take against the PS2's free space.</summary>
public static class InstallQueueSummary
{
    // How to play stands after why there is no artwork, and is what the panel's two lines would cut: a longer reason is the column's alone.
    private const int LongestArt = 90;

    /// <summary>
    /// The result of games that were all installed to <paramref name="target"/>. A game that got no memory card makes it amber, and is in
    /// the headline: "Installed 1 game, without a memory card", "Installed 5 games, 2 without a memory
    /// card", "… with its old memory card", and "… without a new memory card" where they differ in that or it isn't known. Under it why,
    /// where the games share it, with the step that gives them one, and the button that opens PS2 Setup's Memory cards tab where that is the
    /// step; for different reasons, that the Detail column says why. Then why there is no artwork, where that is something to do about, as without the
    /// internet or for want of room in OPL's partition; a game there is none for has it in its Detail alone. Artwork alone stays green. A green result ends
    /// with how to play; an amber one has a step before that, for which Loadout Bay still has to run, and so has artwork that waits until it is known
    /// which partition OPL uses. With <paramref name="bigger"/> its link makes OPL's partition bigger, which the sentences then have as the first way.
    /// </summary>
    public static InstallSaid Installed(IReadOnlyList<BayQueueResult> results, Drives.InstallTarget target, bool bigger = false)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(target);
        var one = results.Count == 1;
        var left = results.Select(result => result.CardLeftOut).OfType<InstallCardLeft>().ToList();
        var art = results.Where(result => result.ArtworkNoRoom == 0).Select(result => result.ArtworkWhy).OfType<string>().ToList();
        var full = results.Where(result => result.ArtworkNoRoom > 0).ToList();
        var waits = results.Any(result => result.ArtworkWaitsForOpl);
        var lines = new List<string>();
        if (left.Count > 0)
        {
            lines.Add(Why(left, bigger));
        }

        if (art.Count > 0)
        {
            // With one that had no room, whose own Detail says so, the reasons are two.
            var missing = art.Count + full.Count(result => result.ArtworkMissing);
            var shared = missing == art.Count && (one || (art.Count > 1 && art.TrueForAll(each => each == art[0])));
            var why = left.Count > 0 ? Artwork.ArtworkTexts.AfterCard(lines[0], art[0]) : art[0];
            lines.Add(!shared || (!waits && why.Length > LongestArt) ? (missing == 1 ? "1 game" : Count(missing) + " games") + " got no artwork: the Detail column says why."
                : one ? why
                : why.Replace("Its artwork", "Their artwork", StringComparison.Ordinal).Replace("was its artwork", "was their artwork", StringComparison.Ordinal));
        }
        else if (full.Count > 0)
        {
            lines.AddRange(NoRoomForArtwork(full, one, bigger, saidFull: lines.Exists(line => line.StartsWith("OPL's partition", StringComparison.Ordinal))));
        }

        return new InstallSaid(
            "Installed " + (one ? "1 game" : Count(results.Count) + " games") + (left.Count == 0 ? string.Empty : ", " + (left.Count < results.Count ? Count(left.Count) + " " : string.Empty) + Cards(left, all: left.Count == results.Count)),
            string.Join(" ", lines),
            left.Count > 0,
            left.Exists(card => card.OpensCards),
            left.Count > 0 || waits ? string.Empty : target.HowToPlay(results.Count));
    }

    /// <summary>The bytes of the memory cards and pictures that found no room in OPL's partition, together; 0 for none.</summary>
    public static long NoRoomFor(IReadOnlyList<BayQueueResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return results.Sum(result => result.ArtworkNoRoom + (result.CardLeftOut is { Why: not InstallCardWhy.Other } card ? (long)card.SizeMb << 20 : 0));
    }

    // What has no artwork, or not all of it, for want of room in OPL's partition, which is said once. Without where, which the headline's page and a drive's
    // "You can remove" say: how to play follows it, and is what would be cut.
    private static IEnumerable<string> NoRoomForArtwork(List<BayQueueResult> full, bool one, bool bigger, bool saidFull)
    {
        var missing = full.Count(result => result.ArtworkMissing);
        var what = missing == 0 ? (one ? "Some of its artwork" : "Some artwork") + " is missing"
            : (one ? "It has" : Count(missing) + " of the games " + (missing == 1 ? "has" : "have")) + " no artwork";
        return saidFull ? [what + (missing == 0 ? " too." : " either.")]
            : bigger ? [what + ": OPL's partition is full."]
            : [what + ": OPL's partition is full.", FilesTexts.MakeRoomInIt];
    }

    /// <summary>
    /// For the line under "Installed 1 of 2 games", which names the games that weren't: how many of those installed got no new memory card,
    /// null for none; and whether the button that opens the Memory cards tab goes with it.
    /// </summary>
    public static (string? Line, bool OpensCards) CardsLeftOut(IReadOnlyList<BayQueueResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var left = results.Select(result => result.CardLeftOut).OfType<InstallCardLeft>().ToList();
        return left.Count == 0 ? (null, false) : (Count(left.Count) + " of those installed got no new memory card: the Detail column says why.", left.Exists(card => card.OpensCards));
    }

    // Why the games got no new card: the one game's own sentence; what several share; else where each one's is.
    private static string Why(List<InstallCardLeft> left, bool bigger)
    {
        return left switch
        {
            [{ Room: not null } one] => one.OldGone is { } gone ? Room(one) + " " + gone : Room(one),
            [var one] => one.Row,
            [{ Room: { } room } first, ..] when left.TrueForAll(card => card.Room == room && card.OldGone is null) =>
                first.Why == InstallCardWhy.OldStays ? CardTexts.InstallOldCardStays(first.SizeMb, left.Count) : Room(first),
            _ => "The Detail column says why.",
        };

        string Room(InstallCardLeft card) => bigger && card.Grows is { } grows ? grows : card.Room!;
    }

    // What the games have: "without a memory card", "with their old memory cards"; of all of several "without memory cards", of some of
    // them, after how many, "without a memory card".
    private static string Cards(List<InstallCardLeft> left, bool all)
    {
        var many = left.Count > 1 && all;
        return left.TrueForAll(card => card.Has == InstallCardHas.None) ? "without " + (many ? "memory cards" : "a memory card")
            : left.TrueForAll(card => card.Has == InstallCardHas.Old) ? "with " + (left.Count > 1 ? "their old memory cards" : "its old memory card")
            : "without " + (many ? "new memory cards" : "a new memory card");
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Such as "3 IN QUEUE · 3 READY · 3.8 GB OF 17.9 GB FREE". Without a Connect, the free space is unknown and only the
    /// total shows. Only ready games count, as only they are sent.
    /// </summary>
    public static string Describe(IReadOnlyCollection<QueuePreviewItem> items, BayFreeSpace? space) => Describe(items, space, 0);

    /// <summary>
    /// As above, with the free space less what an install has sent since it was read, so the figure follows a batch
    /// until the list is read again.
    /// </summary>
    /// <param name="found">How many of them Find a game shows, null while nothing is typed there: "3 OF 14 GAMES" then, as on the pages beside it.</param>
    public static string Describe(IReadOnlyCollection<QueuePreviewItem> items, BayFreeSpace? space, ulong sentBytes, int? found = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (space is not null && sentBytes > 0)
        {
            var sentSectors = sentBytes / FreeSpace.ApaSectorSizeBytes;
            space = space with { FreeSectors = space.FreeSectors > sentSectors ? space.FreeSectors - sentSectors : 0 };
        }

        if (items.Count == 0)
        {
            return string.Empty;
        }

        var ready = items.Where(item => item.Status == QueueItemStatus.Ready).ToList();
        var text = string.Create(CultureInfo.InvariantCulture, $"{(found is null ? items.Count + " IN QUEUE" : Library.GamesTexts.Games(items.Count, found))} · {ready.Count} READY");
        if (ready.Count == 0)
        {
            return text;
        }

        var total = (ulong)ready.Sum(item => item.InstallBytes);
        text += " · " + Gb(total) + " GB";
        if (space is null)
        {
            return text;
        }

        return total <= space.FreeBytes
            ? text + " OF " + Gb(space.FreeBytes) + " GB FREE"
            : text + ", MORE THAN THE " + Gb(space.FreeBytes) + " GB FREE";
    }

    private static string Gb(ulong bytes) => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture);
}
