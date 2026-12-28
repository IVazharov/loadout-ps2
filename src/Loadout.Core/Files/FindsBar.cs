using Loadout.Cards;

namespace Loadout.Files;

/// <summary>What a button of the bar of finds does.</summary>
public enum FindAction
{
    /// <summary>
    /// Asks <see cref="FilesFind.Question"/> where there is one, then gives the file its earlier version back
    /// (<see cref="FilesRunner.RestoreFindAsync"/>), or a folder what its delete took (<see cref="FilesFind.Restore"/>).
    /// </summary>
    PutBack,

    /// <summary>Reads what tells whether the change was cut short (<see cref="FilesRunner.CheckFindAsync"/>).</summary>
    Check,

    /// <summary>Asks <see cref="FilesFind.Question"/>, whose yes closes the change (<see cref="FilesRunner.LeaveFindAsync"/>).</summary>
    AskThenLeave,

    /// <summary>Leaves the file as it is and closes the change, without a question (<see cref="FilesRunner.LeaveFindAsync"/>).</summary>
    Leave,

    /// <summary>Doesn't tell of it again in this session; the change stays recorded (<see cref="FilesPutRights.Declined"/>).</summary>
    NotNow,

    /// <summary>The news were read (<see cref="FilesPutRights.Answered"/>).</summary>
    Ok,
}

/// <summary>A button of the bar of finds.</summary>
public sealed record FindButton(FindAction Action, string Label);

/// <summary>
/// The bar between the Files tab's toolbar and its panes: one change that was cut short at a time, the oldest first, with its news,
/// its buttons, and "1 of 3" (<paramref name="Count"/>; empty for a single one). An answer takes the find away, and the next shows.
/// </summary>
public sealed record FindsBar(FilesFind Find, CardNews News, string Count, IReadOnlyList<FindButton> Buttons)
{
    /// <summary>
    /// The bar for the finds of the PS2 shown (<see cref="FilesPutRights.FindsOf"/>); null for nothing to say. Each stays until it is
    /// answered, also one of a memory card nothing tells of, whichever pages connected since.
    /// </summary>
    public static FindsBar? Of(IReadOnlyList<FilesFind> finds)
    {
        ArgumentNullException.ThrowIfNull(finds);
        return finds.Count == 0 ? null : new FindsBar(finds[0], finds[0].News, finds.Count == 1 ? string.Empty : FilesTexts.FindOf(1, finds.Count), ButtonsOf(finds[0]));
    }

    /// <summary>
    /// The one line Installed Games, Apps and the other tabs of PS2 Setup have, with <see cref="FilesTexts.OpenFiles"/> beside it: for the finds that wait
    /// for an answer, also one that must be checked first, never one that may be of another card. Never in place of an error of the page's own. Null for none.
    /// </summary>
    public static CardNews? Line(IReadOnlyList<FilesFind> finds)
    {
        ArgumentNullException.ThrowIfNull(finds);
        var wait = Waiting(finds);
        return wait.Count == 0 || Place.Of(wait[0].Record.Ps2Path) is not { } at ? null
            : FilesTexts.FindsWait(Place.Named(wait[0].Record.Ps2Path)!, at.Place, wait.Count - 1);
    }

    /// <summary>The path on the PS2 of what that line names, so that the Files tab opens where it is; null without a line.</summary>
    public static string? At(IReadOnlyList<FilesFind> finds)
    {
        ArgumentNullException.ThrowIfNull(finds);
        return Waiting(finds).FirstOrDefault()?.Record.Ps2Path;
    }

    private static List<FilesFind> Waiting(IReadOnlyList<FilesFind> finds) =>
        [.. finds.Where(find => !find.Unsure && (find.News.Kind == CardNewsKind.Warn || find.Check is not null))];

    /// <summary>What a find offers, in the bar and, the first of them, at its folder's note.</summary>
    public static IReadOnlyList<FindButton> ButtonsOf(FilesFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        var leave = new FindButton(FindAction.Leave, FilesTexts.LeaveIt);
        return find.RestoresVersion || find.Restore is not null ? [new(FindAction.PutBack, FilesTexts.PutItBack), find.Unsure ? new(FindAction.NotNow, FilesTexts.NotNow) : leave]
            : find.Check is not null ? [new(FindAction.Check, FilesTexts.CheckIt), leave]
            : find.Question is not null ? [new(FindAction.AskThenLeave, find.Pair ? FilesTexts.ItsChecked : FilesTexts.StopAsking)]
            : find.Pair ? [leave]
            : [new(FindAction.Ok, FilesTexts.Ok)];
    }
}
