namespace Loadout.Setup;

/// <summary>What keeps Loadout Bay busy for PS2 Setup, which then reads and writes nothing through it (P8, P9).</summary>
public enum BayBusy
{
    /// <summary>Nothing: PS2 Setup may use Loadout Bay.</summary>
    None,

    /// <summary>P8: a game installs on the PS2, from Install or Back up discs.</summary>
    Installing,

    /// <summary>P9: Installed Games reads from Loadout Bay.</summary>
    InstalledGamesReads,

    /// <summary>The Apps page uses Loadout Bay (<see cref="SetupTexts.AppsBusy"/>).</summary>
    AppsPage,

    /// <summary>For the Apps page: PS2 Setup's card job uses Loadout Bay (<see cref="Cards.CardTexts.CardJobBusy"/>, J5).</summary>
    CardJob,

    /// <summary>Loadout goes to another PS2: nothing more begins on the one before (<see cref="Loadout.Bay.Ps2Texts.GoesToAnother"/>).</summary>
    AnotherPs2,
}

/// <summary>What PS2 Setup's status does with its busy line once what keeps Loadout Bay busy changed.</summary>
public enum BusyLine
{
    /// <summary>It stays: the same still keeps Loadout Bay busy.</summary>
    Keep,

    /// <summary>The line of what keeps Loadout Bay busy now takes its place.</summary>
    Replace,

    /// <summary>It goes, for the page's own status: nothing keeps Loadout Bay busy any more.</summary>
    Clear,
}

/// <summary>
/// PS2 Setup's line while Loadout Bay is busy (P8, P9) and what happens to it after: a press refused while a
/// game installs shows "Loadout Bay is installing a game", and once the install ends the line goes, or gives way to what keeps
/// Loadout Bay busy then, so it never outlasts what it says.
/// </summary>
public static class SetupBusy
{
    /// <summary>What keeps Loadout Bay busy now, a game's install first, then Installed Games' read, then the Apps page.</summary>
    public static BayBusy Of(bool installing, bool reading, bool appsBusy) =>
        installing ? BayBusy.Installing
        : reading ? BayBusy.InstalledGamesReads
        : appsBusy ? BayBusy.AppsPage
        : BayBusy.None;

    /// <summary>The page's Warn for <paramref name="busy"/> (P8, P9, <see cref="SetupTexts.AppsBusy"/>); null for none.</summary>
    public static (string Headline, string Detail)? Words(BayBusy busy) => busy switch
    {
        BayBusy.Installing => SetupTexts.Installing,
        BayBusy.InstalledGamesReads => SetupTexts.Busy,
        BayBusy.AppsPage => SetupTexts.AppsBusy,
        BayBusy.AnotherPs2 => Bay.Ps2Texts.GoesToAnother,
        _ => null,
    };

    /// <summary>
    /// What keeps Loadout Bay busy for the Apps page now, as <see cref="Of"/> for PS2 Setup: a game's install first, then
    /// Installed Games' read, then PS2 Setup's card job.
    /// </summary>
    public static BayBusy OfApps(bool installing, bool reading, bool cardJob) =>
        installing ? BayBusy.Installing
        : reading ? BayBusy.InstalledGamesReads
        : cardJob ? BayBusy.CardJob
        : BayBusy.None;

    /// <summary>
    /// The Apps page's Warn for <paramref name="busy"/>, in its own words (<see cref="Apps.AppsPage.BayInstalling"/>,
    /// <see cref="Apps.AppsPage.BayReading"/>, <see cref="Cards.CardTexts.CardJobBusy"/>); null for none (J5).
    /// </summary>
    public static (string Headline, string Detail)? AppsWords(BayBusy busy) => busy switch
    {
        BayBusy.Installing => Apps.AppsPage.BayInstalling,
        BayBusy.InstalledGamesReads => Apps.AppsPage.BayReading,
        BayBusy.CardJob => Cards.CardTexts.CardJobBusy,
        BayBusy.AnotherPs2 => Bay.Ps2Texts.GoesToAnother,
        _ => null,
    };

    /// <summary>
    /// Why Installed Games' "Put Loadout Bay on the hard disk…" is off, which the Apps page does for it, in that page's words: a game's install
    /// first, then that page's own work, then PS2 Setup's card job; null while nothing keeps Loadout Bay busy for it.
    /// </summary>
    public static string? PutBayWaits(bool installing, bool appsBusy, bool cardJob)
    {
        var busy = installing ? BayBusy.Installing : appsBusy ? BayBusy.AppsPage : cardJob ? BayBusy.CardJob : BayBusy.None;
        return (AppsWords(busy) ?? Words(busy)) is { } words ? words.Headline + ". " + words.Detail : null;
    }

    /// <summary>
    /// What the status does with the busy line it shows for <paramref name="shown"/> once Loadout Bay is busy for
    /// <paramref name="now"/>: it goes once nothing keeps Loadout Bay busy, gives way to the line of what does now, and stays
    /// while that is still the same. The Apps page's line follows the same rule (J5).
    /// </summary>
    public static BusyLine After(BayBusy shown, BayBusy now) =>
        now == BayBusy.None ? BusyLine.Clear
        : now == shown ? BusyLine.Keep
        : BusyLine.Replace;
}
