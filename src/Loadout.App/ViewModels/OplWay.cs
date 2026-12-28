using Loadout.Bay;

namespace Loadout.App;

/// <summary>
/// "Make OPL's partition bigger…" beside a message that something had no room in it: <paramref name="Wanted"/> bytes of it, 0 where that isn't known, on
/// <paramref name="Ps2"/>, the PS2 the page has read, with the partition OPL used then: once OPL uses another, nothing is asked any more. With
/// <paramref name="StartsBay"/> that one's Loadout Bay is too old to do it, and is itself what had no room: this Loadout's own is started from memory first.
/// </summary>
public sealed record OplWay(long Wanted, ListedPs2? Ps2, bool StartsBay = false);

/// <summary>
/// A person on that way: the page such a message stood on, by its name for the link back, and what goes back to it; null for one that began on the Files tab
/// itself. It lasts from the press to the next thing done on the tab, as its result may lead to the question again.
/// </summary>
public sealed record OplTrip(OplWay Way, string Page, Action? GoBack)
{
    /// <summary>The tab of PS2 Setup whose button it was, which shows the news in place of Files; null for Files.</summary>
    public ISetupTab? ShownOn { get; init; }

    /// <summary>
    /// Whether a message about missing room led here, so that only a bigger partition is asked about; false for the Files tab's own "Change size…", of any size,
    /// where this Loadout's Loadout Bay has to be started first.
    /// </summary>
    public bool FromMessage { get; init; } = true;

    /// <summary>What PS2 Setup showed as it began, null for nothing: that may be of another PS2, for which it then connects again once (<see cref="Connects"/>).</summary>
    public Loadout.Setup.SetupSnapshot? Showed { get; init; }

    /// <summary>True once it has.</summary>
    public bool Connects { get; init; }

    /// <summary>
    /// Whether <paramref name="now"/> may still be the PS2 it began on: by its key, or where one of the two has none, as before a new Loadout Bay was started, by its
    /// address.
    /// </summary>
    public bool IsFor(ListedPs2 now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return Way.Ps2?.MayBe(now) != false;
    }
}
