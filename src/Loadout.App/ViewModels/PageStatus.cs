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

    public static PageStatus NoAddress { get; } = Warn("No PS2 address", "Enter it in Settings.");

    /// <summary>
    /// A page waiting for Loadout Bay's turn as <paramref name="waiting"/>: Busy "Waiting for Loadout Bay" / "Artwork is using
    /// it.", or "The job before it is using it." behind its own page's (the UX review's UX-043).
    /// </summary>
    public static PageStatus WaitingFor(Loadout.Bay.BayUse holder, Loadout.Bay.BayUse waiting) =>
        Busy(Loadout.Bay.BayTurn.Waiting, Loadout.Bay.BayTurn.UsingIt(holder, waiting));

    /// <summary>
    /// A card job's or the automatic backup's news (Core's <see cref="Loadout.Cards.CardNews"/>) as a status shows it, with its
    /// link at the right (the owner's call 4 of task 18's fix round 7a).
    /// </summary>
    public static PageStatus Of(Loadout.Cards.CardNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        var status = news.Kind switch
        {
            Loadout.Cards.CardNewsKind.Busy => Busy(news.Headline, news.Detail),
            Loadout.Cards.CardNewsKind.Ok => Ok(news.Headline, news.Detail),
            Loadout.Cards.CardNewsKind.Warn => Warn(news.Headline, news.Detail),
            Loadout.Cards.CardNewsKind.Info => Idle(news.Headline, news.Detail),
            _ => Error(news.Headline, news.Detail),
        };
        return news.Link is { } link ? status with { Link = link.Label, CardLink = link } : status;
    }

    /// <summary>A card job's news link (Put it back, Show memory card 2, Open the backup, Show in folder) behind <see cref="Link"/>; null for none.</summary>
    public Loadout.Cards.CardNewsLink? CardLink { get; init; }

    /// <summary>
    /// A Loadout Bay failure in a detail line. Without an answer, Install and Artwork point to Connect and
    /// Find Bay, which search the network; they don't search themselves.
    /// </summary>
    public static string BayReason(Loadout.Bay.LoadoutBayException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Unreachable ? failure.Message + " Connect on Installed Games, or Find Bay in Settings." : failure.Message;
    }

    /// <summary>The line the Logs page keeps of it.</summary>
    public string LogLine => Detail.Length == 0 ? Headline + "." : Headline + ". " + Detail;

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
    /// page), which raises the panel's LinkClicked; empty for none.
    /// </summary>
    public string Link { get; init; } = "";

    /// <summary>The same status without its eject offer when it was for another drive than the one picked now.</summary>
    public PageStatus KeepEjectFor(Loadout.Drives.DriveTarget? picked) =>
        Eject is { } drive && (picked is null || !string.Equals(drive.Root, picked.Root, StringComparison.OrdinalIgnoreCase))
            ? this with { Eject = null }
            : this;
}
