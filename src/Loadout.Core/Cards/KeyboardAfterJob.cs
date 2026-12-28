namespace Loadout.Cards;

/// <summary>Where on the Memory cards tab the keyboard may go.</summary>
public enum CardsTabPart
{
    /// <summary>Nowhere on the tab.</summary>
    None,

    /// <summary>The save list, or the card's row where it has none.</summary>
    Saves,

    /// <summary>The card list, at the row of the card selected.</summary>
    Cards,

    /// <summary>Anywhere on the tab.</summary>
    Tab,

    /// <summary>Anywhere in the window.</summary>
    Window,
}

/// <summary>
/// Where the keyboard is, as the tab's view finds it for the rule (<see cref="KeyboardAfterJob"/>). WPF gives the keyboard to the
/// nearest ancestor that takes it when what had it is turned off, hidden or made again: the window itself for a toolbar button a job
/// turned off, the card list itself for a card's row made again, the save list itself for a link or a row inside it that went.
/// </summary>
public enum KeyboardAt
{
    /// <summary>Nothing the user can use has it: nothing, the window itself, or something hidden, off or outside the window.</summary>
    Nowhere,

    /// <summary>The card list itself, on no row.</summary>
    CardList,

    /// <summary>A row of the card list.</summary>
    CardRow,

    /// <summary>The save list itself, on no row.</summary>
    SaveList,

    /// <summary>A row of the save list.</summary>
    SaveRow,

    /// <summary>Anything else on the tab: the filter box, the toolbar, the heading's links, SAVE DETAILS, the news' button.</summary>
    OnTab,

    /// <summary>Anything else in the window: the side rail, PS2 Setup's tabs.</summary>
    Elsewhere,
}

/// <summary>
/// Where the keyboard goes as a job of the Memory cards tab ends, one rule for every job: what began it, a toolbar
/// button that is off while it runs, the news' link or the status' Cancel, may be gone by then, and with it the keyboard. It goes to
/// <paramref name="To"/>, from nowhere, or from <paramref name="Over"/>, but never from any other place, where the user put it. A list
/// itself counts as nowhere (<see cref="Move"/>): WPF leaves the keyboard there when a row is made again, or a link
/// inside it goes, and Down on it then leaves the list (O2).
/// </summary>
public readonly record struct KeyboardAfterJob(CardsTabPart To, CardsTabPart Over)
{
    /// <summary>
    /// After a job on a card as a whole that the list has a row for (<paramref name="onCardRow"/>: Delete this card…, Put it back after it),
    /// the row of the card selected: the one in the place of a card that is gone (<paramref name="cardGone"/>), from anywhere on the tab, as
    /// its own row took the keyboard with it; else the card's, also from another row, once the job had news (<paramref name="hasNews"/>). After every other job the save list.
    /// </summary>
    public static KeyboardAfterJob Of(bool onCardRow, bool hasNews, bool cardGone) =>
        !onCardRow ? new(CardsTabPart.Saves, CardsTabPart.None)
        : new(CardsTabPart.Cards, cardGone ? CardsTabPart.Tab : hasNews ? CardsTabPart.Cards : CardsTabPart.None);

    /// <summary>
    /// After Connect, Connect again or F5 on the tab: the selected card's row, from nowhere, as the button pressed with
    /// the mouse is off while the PS2 is read, which leaves the keyboard on the window itself.
    /// </summary>
    public static KeyboardAfterJob AfterConnect { get; } = new(CardsTabPart.Cards, CardsTabPart.None);

    /// <summary>
    /// After a job of the Files tab, whose lists are its places and its files: the file selected, from nowhere, and also from another row of the
    /// list, where the keyboard may have landed while the job's rows weren't there yet.
    /// </summary>
    public static KeyboardAfterJob AfterFilesJob { get; } = new(CardsTabPart.Saves, CardsTabPart.Saves);

    /// <summary>
    /// After "Show in Files" on another tab: the file selected, from anywhere in the window, as what was pressed for it went with that tab and leaves
    /// the keyboard on PS2 Setup's tabs, where Down goes to the next tab. Until its folder is read, the place's row. Once the file has it, only from another
    /// row of the list, as after a job (<see cref="Holding"/>).
    /// </summary>
    public static KeyboardAfterJob AfterFileAsked { get; } = new(CardsTabPart.Saves, CardsTabPart.Window);

    /// <summary>
    /// Where the keyboard goes from <paramref name="at"/> as the job ends, and again whenever it falls back after it, as rows made
    /// again by the reads that follow the job take it with them, until the user's next key or click (the tab's
    /// view holds that time): <see cref="CardsTabPart.Saves"/> for a row of the save list (the save selected, else the first),
    /// <see cref="CardsTabPart.Cards"/> for the card's row, <see cref="CardsTabPart.None"/> to stay. From nowhere, or from
    /// <see cref="Over"/>, to <see cref="To"/>; a list itself is never a place: its row (<see cref="Settle"/>), the card list's
    /// to <see cref="To"/> where the card's row is <see cref="Over"/>; and the save list gives the card's row where it lists no save
    /// (<paramref name="savesListed"/> false), so the keyboard never rests on a list with no row in it.
    /// </summary>
    public CardsTabPart Move(KeyboardAt at, bool savesListed)
    {
        var to = at switch
        {
            KeyboardAt.CardList => In(Over, KeyboardAt.CardRow) ? To : CardsTabPart.Cards,
            KeyboardAt.SaveList => CardsTabPart.Saves,
            KeyboardAt.Nowhere => To,
            _ when In(Over, at) => To,
            _ => CardsTabPart.None,
        };
        return to == CardsTabPart.Saves && !savesListed ? CardsTabPart.Cards : to;
    }

    /// <summary>
    /// Where the keyboard goes from <paramref name="at"/> at any time, a job or none: from the card list itself to the card's row,
    /// from the save list itself to its row while it lists a save; else it stays, an empty save list too, so Tab goes through it as
    /// through any control.
    /// </summary>
    public static CardsTabPart Settle(KeyboardAt at, bool savesListed) => at switch
    {
        KeyboardAt.CardList => CardsTabPart.Cards,
        KeyboardAt.SaveList when savesListed => CardsTabPart.Saves,
        _ => CardsTabPart.None,
    };

    /// <summary>
    /// The rule held on after <see cref="Move"/> gave <paramref name="moved"/>: where a job on the save list gave the card's row for
    /// want of a save listed (<paramref name="savesListed"/> false), that row is the rule's own place from then on, and the keyboard
    /// goes on from it to a save once the card lists its saves: OPL's card on the hard disk lists them only after its
    /// whole read, and a memory card a delete emptied lists those Put them back wrote only once it is read again. A rule that takes the
    /// keyboard from anywhere in the window does so once. Else as it was.
    /// </summary>
    public KeyboardAfterJob Holding(CardsTabPart moved, bool savesListed) =>
        To == CardsTabPart.Saves && moved == CardsTabPart.Cards && !savesListed ? this with { Over = CardsTabPart.Cards }
        : Over == CardsTabPart.Window ? this with { Over = To } : this;

    private static bool In(CardsTabPart over, KeyboardAt at) => over switch
    {
        CardsTabPart.Window => true,
        CardsTabPart.Tab => at is not KeyboardAt.Elsewhere,
        CardsTabPart.Cards => at is KeyboardAt.CardRow,
        CardsTabPart.Saves => at is KeyboardAt.SaveRow,
        _ => false,
    };
}
