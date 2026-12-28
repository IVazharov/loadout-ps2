namespace Loadout.Bay;

/// <summary>
/// Installed Games' card while the page has no list. Until a PS2 was connected once it says what Loadout Bay is and how it gets onto the PS2,
/// which nothing else in Loadout does, with a link to the README's Get started (<see cref="OffersGuide"/>); and a Loadout that carries Loadout Bay
/// puts it on a stick from there (<see cref="OffersStick"/>), after which the card is what to do on the PS2 (<see cref="Steps"/>).
/// </summary>
public sealed record EmptyGames(string Headline, string Detail, bool OffersGuide)
{
    /// <summary>The link "Put Loadout Bay on a USB stick…".</summary>
    public bool OffersStick { get; init; }

    /// <summary>What to do on the PS2, once Loadout Bay is on a stick; empty else.</summary>
    public IReadOnlyList<BayStep> Steps { get; init; } = [];

    /// <summary>The card's last line, for whoever needs none of it: a PS2 without a hard disk plays from a stick, which Installed Games' picker has. Empty once Loadout Bay is on a stick, and later.</summary>
    public string WithoutHardDisk => OffersGuide && Steps.Count == 0 ? "No hard disk in your PS2, like a slim one? Plug a USB stick into this PC and pick it at GAMES ON." : string.Empty;

    /// <param name="noGamesOnPs2">Connected, and the PS2's hard disk has no games.</param>
    /// <param name="everConnected">A PS2 was connected with this Loadout's data folder, now or before.</param>
    /// <param name="carriesBay">This Loadout has a loadout-bay.elf inside, as every release does.</param>
    /// <param name="onStick">What it was put on; null before.</param>
    public static EmptyGames Of(bool noGamesOnPs2, bool everConnected, bool carriesBay, BayOnStick? onStick) =>
        noGamesOnPs2 ? new("No games on the PS2's hard disk yet", "Install sends disc images to Loadout Bay, and they show here.", OffersGuide: false)
        : everConnected ? new("No game list yet", BaySearch.Start(hasAddress: true), OffersGuide: false)
        : !carriesBay ? new(
            "Connect your PS2",
            "Loadout Bay is Loadout's program for the PS2, a download of its own. Copy its loadout-bay.elf to a USB stick, start it on the PS2 with wLaunchELF, then press Connect.",
            OffersGuide: true)
        : onStick is null ? new(
            "Connect your PS2",
            "Loadout Bay is Loadout's program for the PS2. Put it on a USB stick, start it on the PS2 with wLaunchELF, then press Connect.",
            OffersGuide: true) { OffersStick = true }
        : new("Start Loadout Bay on the PS2", string.Empty, OffersGuide: true) { OffersStick = true, Steps = BayStickTexts.Steps(onStick) };
}
