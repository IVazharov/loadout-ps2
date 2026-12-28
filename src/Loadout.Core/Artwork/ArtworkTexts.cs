using System.Globalization;
using Loadout.Files;

namespace Loadout.Artwork;

/// <summary>The Artwork page's words.</summary>
public static class ArtworkTexts
{
    /// <summary>The column's cell: "Not looked for yet", "None online", or how many pictures this PC has, "5 pictures, 1 yours" with own ones among them.</summary>
    public static string Cell(DiscArtwork artwork)
    {
        ArgumentNullException.ThrowIfNull(artwork);
        return artwork.Here.Count > 0 ? Pictures(artwork.Here.Count) + Yours(artwork.Own.Count, artwork.Here.Count, ", ", string.Empty) : artwork.HasNone ? "None online" : "Not looked for yet";
    }

    /// <summary>The cell's tooltip, such as "Cover, icon. Not found on 25 Dec 2026: background, 2 screenshots."; null while there is nothing to say.</summary>
    public static string? Tip(DiscArtwork artwork)
    {
        ArgumentNullException.ThrowIfNull(artwork);
        var unasked = OplArtCatalog.Kinds.Except(artwork.Here).Except(artwork.NotOnline).ToList();
        if (unasked.Count == OplArtCatalog.Kinds.Count)
        {
            return null;
        }

        var here = Names(artwork.Here, artwork.Own);
        var parts = new[]
        {
            here.Length == 0 ? string.Empty : char.ToUpperInvariant(here[0]) + here[1..] + ".",
            artwork.NotOnline.Count == 0 ? string.Empty
                : "Not found" + (artwork.Day is { } day ? " on " + day.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : string.Empty) + ": " + Names(artwork.NotOnline) + ".",
            unasked.Count == 0 ? string.Empty : "Not looked for yet: " + Names(unasked) + ".",
        };
        return string.Join(" ", parts.Where(part => part.Length > 0));
    }

    /// <summary>The Detail of a game just installed for which the website has no picture.</summary>
    public const string NoneFound = "No artwork found";

    /// <summary>The same of a game nobody could look for, by how the look went; null where it was answered for.</summary>
    public static string? NotDownloaded(ArtworkLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        return look.IsWhole ? null
            : look.NotKept ? "No artwork: it couldn't be kept on this PC. Is its disk full?"
            : look.Stopped ? "No artwork: is this PC on the internet?"
            : "No artwork: the website gave no answer.";
    }

    /// <summary>The same of artwork that is on this PC and didn't get to the PS2 or the drive: "Its artwork wasn't sent: …".</summary>
    internal static string NotThere(string done, string why) => "Its artwork wasn't " + done + ": " + why.TrimEnd().TrimEnd('.') + ".";

    /// <summary>
    /// That, after <paramref name="card"/>, why the same game got no memory card: a reason the two share, as where it isn't known which partition OPL uses,
    /// is said once.
    /// </summary>
    internal static string AfterCard(string card, string artwork)
    {
        var at = artwork.IndexOf(": ", StringComparison.Ordinal);
        return at > 0 && card.Contains(artwork[(at + 2)..].TrimEnd('.'), StringComparison.Ordinal) ? "Nor was its artwork " + artwork[..at].Split(' ')[^1] + "." : artwork;
    }

    /// <summary>The page header's summary: "15 GAMES · 13 WITH ARTWORK", or "3 OF 15 GAMES · …" while Find a game shows some of them.</summary>
    public static string Summary(int games, int with, int? found = null) => games == 0 ? string.Empty
        : Library.GamesTexts.Games(games, found) + " · " + Number(with) + " WITH ARTWORK";

    /// <summary>
    /// The status at rest, for the list's games: what the header (<see cref="Summary"/>) doesn't say, as which weren't looked for.
    /// <paramref name="send"/> is what Send does with the artwork.
    /// </summary>
    public static (string Headline, string Detail) AtRest(IReadOnlyCollection<DiscArtwork> games, string send)
    {
        ArgumentNullException.ThrowIfNull(games);
        var never = games.Count(game => game.Here.Count == 0 && game.NotOnline.Count == 0);
        if (never > 0)
        {
            return (Games(never) + (never == 1 ? " wasn't" : " weren't") + " looked for yet", "Download artwork looks for " + (never == 1 ? "it." : "them."));
        }

        if (!games.All(game => game.IsLookedFor))
        {
            return ("Some pictures weren't looked for yet", "Download artwork looks for them.");
        }

        var without = games.Count(game => game.Here.Count == 0);
        return without == games.Count ? ("No artwork found online", "There is none for " + (without == 1 ? "this game." : "these games."))
            : without > 0 ? (Games(without) + (without == 1 ? " has" : " have") + " no artwork online", send)
            : (games.Count == 1 ? "The game has artwork on this PC" : "Every game has artwork on this PC", send);
    }

    /// <summary>The news of a look, and whether it got its answers: false is amber.</summary>
    public static (string Headline, string Detail, bool Ok) Looked(ArtworkSearch search, string send)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (search.NotKept)
        {
            return ("Artwork couldn't be kept on this PC", "Is its disk full? What was downloaded before stays.", false);
        }

        if (search.Stopped)
        {
            return search.LookedFor == 0
                ? ("Couldn't look for artwork", "Is this PC on the internet? What was downloaded before stays.", false)
                : ("Looked for " + Number(search.LookedFor) + " of " + Games(search.Games), "Then the website stopped answering. Download artwork goes on.", false);
        }

        var headline = search.WithNew == 0 ? "No new artwork found" : "Found artwork for " + Games(search.WithNew);
        var left = search.Games - search.LookedFor;
        if (left > 0)
        {
            return (headline, "The website gave no answer about a picture of " + Games(left) + ". Download artwork asks again.", false);
        }

        var none = search.WithNone == 0 ? string.Empty : (search.WithNew == 0 ? Games(search.WithNone) : Number(search.WithNone)) + (search.WithNone == 1 ? " has" : " have") + " none online.";
        return (headline,
            search.WithNew > 0 ? (none + " " + send).TrimStart()
                : none.Length > 0 ? none : "What there is online is on this PC already.",
            true);
    }

    /// <summary>
    /// The news of a send to <paramref name="where"/>, "the PS2" or a drive: <paramref name="kept"/> were there, <paramref name="unlooked"/> of the
    /// games have none as nobody looked for it, <paramref name="none"/> have none online; <paramref name="see"/> is where to see them. With
    /// <paramref name="tookAway"/>, own pictures the person had taken away on this PC are gone there too. Of the <paramref name="failed"/>, <paramref name="full"/>
    /// found no room in OPL's partition, which is said first; without <paramref name="bigger"/>, the link that makes it bigger, what makes room in it.
    /// <paramref name="why"/> is why the others failed (<see cref="Library.GamesTexts.Why"/>).
    /// </summary>
    public static (string Headline, string Detail, bool Ok) Sent(string where, string did, int sent, int of, int kept, int unlooked, int none, int failed, string see, int tookAway = 0, int full = 0, bool bigger = false, string why = Library.GamesTexts.LogsHasThem)
    {
        ArgumentException.ThrowIfNullOrEmpty(where);
        var headline = of > 0 ? did + " " + Number(sent) + " of " + Pictures(of) + (did == "Sent" ? string.Empty : " to " + where)
            : tookAway > 0 ? "Took " + Pictures(tookAway) + " away from " + where
            : kept > 0 ? char.ToUpperInvariant(where[0]) + where[1..] + " has all of it already"
            : "There is no artwork to " + (did == "Sent" ? "send" : "copy") + " yet";
        var parts = new[]
        {
            full > 0 ? "OPL's partition is full, so " + Number(full) + (full == 1 ? " wasn't sent." : " weren't sent.") : sent > 0 ? see : string.Empty,
            full > 0 && !bigger ? FilesTexts.MakeRoomInIt : string.Empty,
            of > 0 && kept > 0 ? Number(kept) + (kept == 1 ? " was there already." : " were there already.") : string.Empty,
            of > 0 && tookAway > 0 ? "Took " + Pictures(tookAway) + " away." : string.Empty,
            unlooked > 0 ? Games(unlooked) + (unlooked == 1 ? " has" : " have") + " none on this PC yet: Download artwork first." : string.Empty,
            none > 0 ? Games(none) + (none == 1 ? " has" : " have") + " none online." : string.Empty,
            failed > full ? Pictures(failed - full) + " couldn't be written" + (why == Library.GamesTexts.LogsHasThem ? ": " : ". ") + why : string.Empty,
        };
        return (headline, string.Join(" ", parts.Where(part => part.Length > 0)), failed == 0);
    }

    // "Cover (yours), icon, background, 2 screenshots", those of own being the person's.
    private static string Names(IEnumerable<OplArtKind> kinds, IReadOnlyList<OplArtKind>? own = null)
    {
        var all = kinds.ToList();
        own ??= [];
        static bool IsShot(OplArtKind kind) => kind is OplArtKind.Screenshot1 or OplArtKind.Screenshot2;
        var shots = all.Count(IsShot);
        var names = new[] { (OplArtKind.Cover, "cover"), (OplArtKind.Icon, "icon"), (OplArtKind.Background, "background") }
            .Where(kind => all.Contains(kind.Item1)).Select(kind => kind.Item2 + (own.Contains(kind.Item1) ? " (yours)" : string.Empty));
        return string.Join(", ", shots == 0 ? names : names.Append((shots == 1 ? "1 screenshot" : "2 screenshots") + Yours(own.Count(IsShot), shots, " (", ")")));
    }

    // How many of some pictures are the person's own: "1 yours", "yours" where all are, nothing for none.
    private static string Yours(int own, int of, string before, string after) =>
        own == 0 ? string.Empty : before + (own == of ? "yours" : Number(own) + " yours") + after;

    private static string Games(int count) => count == 1 ? "1 game" : Number(count) + " games";

    private static string Pictures(int count) => count == 1 ? "1 picture" : Number(count) + " pictures";

    private static string Number(int count) => count.ToString("N0", CultureInfo.InvariantCulture);
}
