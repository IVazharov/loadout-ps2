using System.IO;

namespace Loadout.App;

/// <summary>The kinds of the status panel, each with its stripe colour and icon.</summary>
public enum StatusKind
{
    Idle,
    Busy,
    Ok,
    Warn,
    Error,
}

/// <summary>
/// What a page's status panel shows: a headline of what is happening or what happened, one line of
/// detail with the numbers and the next step, and the progress: <c>null</c> for no bar, NaN while
/// how far is not known.
/// </summary>
public sealed record PageStatus(StatusKind Kind, string Headline, string Detail = "", double? Percent = null)
{
    public static PageStatus Idle(string headline, string detail = "") => new(StatusKind.Idle, headline, detail);

    /// <summary>Busy, with an indeterminate bar unless the percent is known.</summary>
    public static PageStatus Busy(string headline, string detail = "", double percent = double.NaN) => new(StatusKind.Busy, headline, detail, percent);

    public static PageStatus Ok(string headline, string detail = "") => new(StatusKind.Ok, headline, detail);

    public static PageStatus Warn(string headline, string detail = "") => new(StatusKind.Warn, headline, detail);

    public static PageStatus Error(string headline, string detail = "") => new(StatusKind.Error, headline, detail);

    /// <summary>
    /// A page that needs the PS2 while Settings has no address, with the way there: an install, a send, or a Connect with the network search off,
    /// which else looks for the PS2 itself.
    /// </summary>
    public static PageStatus NoAddress =>
        Warn(Loadout.Bay.BaySearch.NoAddressHeadline, Loadout.Bay.BaySearch.NoAddress(StartOptions.Current.Search)) with { Link = Loadout.Setup.SetupTexts.SettingsLink };

    /// <summary>
    /// A page waiting for Loadout Bay's turn as <paramref name="waiting"/>: Busy "Waiting for Loadout Bay" / "Artwork is using
    /// it.", or "The job before it is using it." behind its own page's.
    /// </summary>
    public static PageStatus WaitingFor(Loadout.Bay.BayUse holder, Loadout.Bay.BayUse waiting) =>
        Busy(Loadout.Bay.BayTurn.Waiting, Loadout.Bay.BayTurn.UsingIt(holder, waiting));

    /// <summary>
    /// This status, or <paramref name="line"/> over it: what runs beside the page's own work (the look for the Files tab's changes cut
    /// short), only while the page is idle and has no warning or error of its own to show. The page's own status is never set for it, so
    /// it is there, as it is by then, once the line goes.
    /// </summary>
    public PageStatus Under(Loadout.Cards.CardNews? line) => line is not null && Kind is StatusKind.Idle or StatusKind.Ok ? Of(line) : this;

    /// <summary>
    /// This status, or over it that changes to the PS2's files wait on the Files tab, with the way there (Core's
    /// <see cref="Loadout.Files.FindsBar.Line"/>), while the page has nothing to say but how its read went: never over a warning, an error or what
    /// runs. <paramref name="finds"/> is null where the page shows none.
    /// </summary>
    public PageStatus UnderFinds(IReadOnlyList<Loadout.Files.FilesFind>? finds) =>
        finds is not null && Kind is StatusKind.Idle or StatusKind.Ok && Loadout.Files.FindsBar.Line(finds) is { } line
            ? Of(line) with { Link = Loadout.Files.FilesTexts.OpenFiles, OpensAt = Loadout.Files.FindsBar.At(finds) } : this;

    /// <summary>
    /// This status, or over it what the Connect found of OPL's partition, while the page has nothing to say but how its read went. The Files tab
    /// has its buttons, and the way there is the link: straight to the choice where OPL's setting is lost, and to a change that runs. <paramref name="finding"/> is null
    /// where the page shows none.
    /// </summary>
    public PageStatus UnderOpl(Loadout.Files.OplFinding? finding) =>
        finding is null || Kind is not (StatusKind.Idle or StatusKind.Ok) ? this

        // A removal nobody saw the end of: its copies are on this PC, which any page shows.
        : finding.Folder is { } folder ? Of(new Loadout.Files.FilesResult(finding.News) { ShowOnPc = folder })
        : Of(finding.NewsElsewhere) with
        {
            Link = finding.Act switch
            {
                Loadout.Files.OplFindingAct.Choose => Loadout.Files.FilesTexts.OplChooseLink,
                Loadout.Files.OplFindingAct.Watch => Loadout.Files.FilesTexts.OplWatchLink,
                _ => Loadout.Files.FilesTexts.OpenFiles,
            },
            OpensAt = OplsPartition,
        };

    /// <summary>
    /// A read that failed: <paramref name="otherwise"/>, or, while the PS2 changes OPL's partition and tells nothing else, that it does. One that didn't
    /// reach the PS2, or not to its end, is <see cref="NotReached"/>.
    /// </summary>
    public static PageStatus NotRead(Loadout.Bay.LoadoutBayException failure, PageStatus otherwise)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.BusyWith == Loadout.Bay.BayBusyWith.OplJob ? Of(Loadout.Files.OplFinding.Running.News)
            : otherwise with { NotReached = failure is { Status: 0, NeedsNewerBay: false, InnerException: not InvalidDataException } };
    }

    /// <summary>
    /// True where a Connect or a read says that it didn't reach the PS2, or not to its end: that is over once another page's Connect does. Never of what a
    /// job came to, which stays whatever ended it.
    /// </summary>
    public bool NotReached { get; init; }

    /// <summary>True for that: a page that has nothing of the PS2 to show then says so on its card too, with nothing to press.</summary>
    public bool OplRuns => Headline == Loadout.Files.OplFinding.Running.News.Headline;

    /// <summary>
    /// A card job's or the automatic backup's news (Core's <see cref="Loadout.Cards.CardNews"/>) as a status shows it, with its
    /// link at the right.
    /// </summary>
    public static PageStatus Of(Loadout.Cards.CardNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        var status = news.Kind switch
        {
            Loadout.Cards.CardNewsKind.Busy => Busy(news.Headline, news.Detail, news.Percent ?? double.NaN),
            Loadout.Cards.CardNewsKind.Ok => Ok(news.Headline, news.Detail),
            Loadout.Cards.CardNewsKind.Warn => Warn(news.Headline, news.Detail),
            Loadout.Cards.CardNewsKind.Info => Idle(news.Headline, news.Detail),
            _ => Error(news.Headline, news.Detail),
        };
        return news.Link is { } link ? status with { Link = link.Label, CardLink = link }

            // Whatever has to wait for a change of OPL's partition that runs leads to it, on every page.
            : news == Loadout.Files.OplFinding.Running.News ? status with { Link = Loadout.Files.FilesTexts.OplWatchLink }
            : status;
    }

    /// <summary>A card job's news link (Put it back, Show memory card 2, Open the backup, Show in folder) behind <see cref="Link"/>; null for none.</summary>
    public Loadout.Cards.CardNewsLink? CardLink { get; init; }

    /// <summary>
    /// A Loadout Bay failure in a detail line. Without an answer, Install, Artwork and Apps point to Connect on Installed Games, which
    /// searches the network; they don't search themselves. The port and Windows' own words are for the Logs page (<see cref="LogPath"/>).
    /// </summary>
    public static string BayReason(Loadout.Bay.LoadoutBayException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Unreachable ? failure.Message + " " + Loadout.Bay.BaySearch.LooksForIt : failure.Message;
    }

    /// <summary>The line the Logs page keeps of it, with what a Loadout Bay failure is about (<see cref="LogPath"/>), which the page itself doesn't show.</summary>
    public string LogLine => Loadout.Bay.LoadoutBayException.WithPath(Detail.Length == 0 ? Headline + "." : Headline + ". " + Detail, LogPath);

    /// <summary>
    /// The path on the PS2 a Loadout Bay failure is about, or of a connection nothing took its port and Windows' own words
    /// (<see cref="Loadout.Bay.LoadoutBayException.LogNote"/>), or the address of the PS2 that was read, for the Logs page alone; null for none.
    /// </summary>
    public string? LogPath { get; init; }

    /// <summary>A second line for the whole of a batch, such as "All 3: 3.24 of 9.71 GB", or empty.</summary>
    public string Overall { get; init; } = "";

    /// <summary>How far the whole batch is, 0 to 100, under <see cref="Overall"/>; null for none.</summary>
    public double? OverallPercent { get; init; }

    /// <summary>The drive a finished status offers to eject ("Eject X:" laid over the panel's end), or null.</summary>
    public Loadout.Drives.DriveTarget? Eject { get; init; }

    public bool OffersEject => Eject is not null;

    public string EjectLabel => Eject is { } drive ? "Eject " + drive.Letter : string.Empty;

    /// <summary>
    /// A link the panel lays over its end, such as "Open PS2 Setup" beside a save of PS2 Setup cut short (P12 on another
    /// page), which raises the panel's LinkClicked; empty for none. Whatever has to wait because OPL's setting is lost leads to the choice of
    /// its partition by itself, on every page (<see cref="Loadout.Files.OplChoices.LeadsHere"/>), and whatever has to wait for a change of it that
    /// runs, as an install from Back up discs, to that change's progress (<see cref="Loadout.Files.OplFinding.LeadsToIt"/>).
    /// </summary>
    public string Link
    {
        get => field.Length > 0 || CardLink is not null ? field
            : Loadout.Files.OplChoices.LeadsHere(Detail) ? Loadout.Files.FilesTexts.OplChooseLink
            : Loadout.Files.OplFinding.LeadsToIt(Detail) ? Loadout.Files.FilesTexts.OplWatchLink
            : field;
        init;
    } = "";

    /// <summary>
    /// True where <see cref="Link"/> is the one thing to do next, which the page's own amber button isn't: it is amber then, and that one plain, as beside
    /// a Loadout Bay that wasn't updated for want of room, whose Update Loadout Bay would only say the same again.
    /// </summary>
    public bool LinkIsNext { get; init; }

    /// <summary>
    /// Where "Open Files" opens PS2 Setup's Files tab: what is at this path on the PS2, selected, or <see cref="OplsPartition"/>; null for the tab as it is.
    /// </summary>
    public string? OpensAt { get; init; }

    /// <summary>For <see cref="OpensAt"/>: the partition OPL uses on the PS2 the tab then shows.</summary>
    public const string OplsPartition = "opl";

    /// <summary>A second link, left of <see cref="Link"/>, such as "Show on this PC" beside "Put it back"; empty for none, and never without the first.</summary>
    public string SecondLink { get; init; } = "";

    /// <summary>What "Show in Files" on another page than PS2 Setup shows: its path on the PS2, and the PS2 it was listed on; null for a status without it.</summary>
    public (string Path, Loadout.Bay.ListedPs2 Ps2)? InFiles { get; init; }

    /// <summary>What <see cref="Link"/> leads to where it is "Make OPL's partition bigger…"; null for any other.</summary>
    public OplWay? Opl { get; init; }

    /// <summary>This status with that link in place of its own, for something that had no room in OPL's partition; as it is where <paramref name="way"/> is null.</summary>
    public PageStatus WithWay(OplWay? way) => way is null ? this : this with { Link = Loadout.Files.FilesTexts.MakeOplBigger, Opl = way };

    /// <summary>Where "Back to Apps" leads, which is <see cref="SecondLink"/>, or <see cref="Link"/> alone; null for a status without it.</summary>
    public OplTrip? Back { get; init; }

    /// <summary>
    /// This status with the link back to where <paramref name="trip"/> began, left of its own where it has one: what comes next stays the first. As it is for one that began here.
    /// </summary>
    public PageStatus WithBack(OplTrip trip)
    {
        ArgumentNullException.ThrowIfNull(trip);
        var label = trip.GoBack is null ? "" : Loadout.Files.FilesTexts.BackTo(trip.Page);
        return label.Length == 0 ? this : Link.Length == 0 ? this with { Link = label, Back = trip } : this with { SecondLink = label, Back = trip };
    }

    /// <summary>The same without that link, where <paramref name="now"/>, which a page has just connected to, is another PS2 than the one that page listed.</summary>
    public PageStatus BackFor(Loadout.Bay.ListedPs2 now) =>
        Back?.IsFor(now) != false ? this : SecondLink.Length > 0 ? this with { SecondLink = "", Back = null } : this with { Link = "", Back = null };

    /// <summary>What a job of the Files tab ended with, whose copies on this PC the links are about; null for any other status.</summary>
    public Loadout.Files.FilesResult? Files { get; init; }

    /// <summary>
    /// How a job of the Files tab ended, with the links that bring back what a delete took and show the copies on this PC, or what comes next of a
    /// change of OPL's partition: they stay until the tab's next action or a Connect.
    /// </summary>
    public static PageStatus Of(Loadout.Files.FilesResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // A cut change's link is its bar's.
        var status = Of(result.News with { Link = null }) with { Files = result };
        var show = result.ShowOnPc is null ? "" : Loadout.Files.FilesTexts.ShowOnPcLink;
        return result.NextLabel is { } next ? status with { Link = next, SecondLink = show }
            : status.Link.Length > 0 ? status
            : result.Restore is { } restore ? status with { Link = Loadout.Files.FilesTexts.PutBackLinkOf(restore), SecondLink = show } : status with { Link = show };
    }

    /// <summary>The same status without its eject offer when it was for another drive than the one picked now.</summary>
    public PageStatus KeepEjectFor(Loadout.Drives.DriveTarget? picked) =>
        Eject is { } drive && (picked is null || !string.Equals(drive.Root, picked.Root, StringComparison.OrdinalIgnoreCase))
            ? this with { Eject = null }
            : this;
}
