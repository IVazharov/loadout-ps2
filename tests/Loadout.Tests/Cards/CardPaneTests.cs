using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Cards;

/// <summary>
/// The selected card's side of the Memory cards tab (the design's "The card's heading", its links and right-click menu, and
/// the design's empty states M1 to M9, M20 and M23): what each card's heading and line say, which links and menu items it
/// has, when each is off and why, and which empty state shows.
/// </summary>
public sealed class CardPaneTests
{
    private const string Kh2Card = "SLUS_210.05_0";

    private const string Usb = "USBSTICK (X:)";

    private const string Startup = "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….";

    private const string Unread = "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.";

    private static readonly CardSource OplKh2 = new(CardSourceKind.OplOnHdd, "c0ffee|" + Kh2Card, "Kingdom Hearts II", "OPL " + Kh2Card, "OPL's card for Kingdom Hearts II");

    private static readonly CardSource DriveKh2 = new(CardSourceKind.OplOnDrive, "x|" + Kh2Card, "Kingdom Hearts II", "OPL " + Kh2Card, "OPL's card for Kingdom Hearts II on " + Usb);

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private static readonly DateTimeOffset Made = new(new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local));

    [Theory]
    [InlineData(Ps2Shown.NotConnected)]
    [InlineData(Ps2Shown.Unreachable)]
    public void ThePs2NotConnectedShowsM1AndNothingElse(Ps2Shown ps2)
    {
        var view = CardPane.Of(new CardPaneInput { Kind = CardItemKind.ThePs2, Name = "The PS2", Ps2 = ps2, OurVersion = "0.12.0" });

        Assert.Equal(CardEmptyKind.NotConnected, view.Empty!.Kind);
        Assert.Equal(Parts(CardTexts.NotConnectedCard()), Parts(view.Empty.Card));
        AssertNoHeading(view);
        Assert.Empty(view.Menu);
    }

    // While a game installs, whatever the page couldn't read before: nothing to press.
    [Theory]
    [InlineData(Ps2Shown.NotConnected)]
    [InlineData(Ps2Shown.NeedsNewerBay)]
    public void ThePs2ThatInstallsAGameSaysThat(Ps2Shown ps2)
    {
        var view = CardPane.Of(new CardPaneInput { Kind = CardItemKind.ThePs2, Name = "The PS2", Ps2 = ps2, Installing = true, OurVersion = "0.12.0" });

        Assert.Equal((CardEmptyKind.Installing, "The PS2 is installing a game", 0), (view.Empty!.Kind, view.Empty.Card.Headline, view.Empty.Card.Buttons.Count));
        AssertNoHeading(view);
    }

    [Fact]
    public void ThePs2WithALoadoutBayTooOldShowsM3()
    {
        var view = CardPane.Of(new CardPaneInput { Kind = CardItemKind.ThePs2, Name = "The PS2", Ps2 = Ps2Shown.NeedsNewerBay, OurVersion = "0.12.0" });

        Assert.Equal(CardEmptyKind.TooOld, view.Empty!.Kind);
        Assert.Equal(
            ("Update Loadout Bay to see the PS2's memory cards", "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its cards."),
            (view.Empty.Card.Headline, view.Empty.Card.Detail));
        AssertNoHeading(view);
        Assert.Empty(view.Menu);
    }

    [Fact]
    public void AMemoryCardsHeadingSaysItsSavesAndFreeRoom()
    {
        var view = CardPane.Of(Slot(0, Ready(12, 3_412, total: null)));

        Assert.Equal(("MEMORY CARD 1", "12 saves · 3.3 MB free", false, null), (view.Heading, view.Line, view.LineIsWarn, view.Tip));
        Assert.Null(view.Empty);
        var link = Assert.Single(view.Links);
        Assert.Equal(new CardCommandState(CardCommand.BackUpWholeCard, "Back up the _whole card", CardTexts.BackUpWholeCardTip, true, null), link);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.BackUpWholeCard, "_Back up the whole card", CardTexts.BackUpWholeCardTip, true, null),
                new CardCommandState(CardCommand.Format, "_Format…", CardTexts.FormatTip, true, null) { StartsGroup = true },
            ],
            view.Menu);

        // "of 7.8 MB" only when the card's size is known.
        Assert.Equal("12 saves · 3.3 MB free of 7.8 MB", CardPane.Of(Slot(0, Ready(12, 3_412, total: 8_000))).Line);
    }

    [Fact]
    public void ALauncherOnAMemoryCardGoesFirstAndItsFormatIsRefusedAtTheControl()
    {
        var fmcb = Ready(12, 3_412, total: null, facts: MemoryFacts(0, ["FreeMcBoot"], ("SYS-CONF", ["FREEMCB.CNF"]), ("BASLUS-21005KH2", ["icon.sys"])));
        var view = CardPane.Of(Slot(0, fmcb));

        Assert.Equal("FreeMcBoot starts the PS2 from this card · 12 saves · 3.3 MB free", view.Line);
        Assert.Equal(new CardCommandState(CardCommand.Format, "_Format…", CardTexts.FormatTip, false, Startup) { StartsGroup = true }, view.Menu[1]);
        Assert.True(view.Menu[0].IsEnabled);
    }

    [Fact]
    public void AMultiInstallSaysSoAndItsTooltipOnlyOnceItsSavesCanBeChanged()
    {
        // Before the PCSX2 check passes, the line, and no tooltip that says saves can be added.
        var onlyRead = Ready(12, 3_412, total: null, facts: MemoryFacts(0, ["FreeMcBoot"], multiInstall: true), readOnly: CardTexts.MultiInstall);
        var view = CardPane.Of(Slot(0, onlyRead));
        Assert.Equal("A FreeMcBoot multi-install, for several PS2 models, so Loadout only reads this card · 12 saves · 3.3 MB free", view.Line);
        Assert.Null(view.Tip);
        Assert.Equal("Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….", view.Menu[1].Reason);

        // Once its saves can be changed.
        var writable = onlyRead with { ReadOnlyReason = null };
        view = CardPane.Of(Slot(0, writable));
        Assert.Equal("FreeMcBoot starts the PS2 from this card, set up for several PS2 models · 12 saves · 3.3 MB free", view.Line);
        Assert.Equal(CardTexts.MultiInstallTip, view.Tip);
    }

    [Fact]
    public void AMemoryCardBeingReadShowsItsHeadingWithItsLinksOff()
    {
        var view = CardPane.Of(Slot(1, null));

        Assert.Equal(("MEMORY CARD 2", "Reading…"), (view.Heading, view.Line));
        Assert.Null(view.Empty);
        Assert.Equal(new CardCommandState(CardCommand.BackUpWholeCard, "Back up the _whole card", CardTexts.BackUpWholeCardTip, false, "Reading…"), Assert.Single(view.Links));
        Assert.All(view.Menu, item => Assert.Equal((false, "Reading…"), (item.IsEnabled, item.Reason)));
    }

    [Fact]
    public void ASlotThatHoldsNoCardShowsM5WithMx4siosSentenceInSlot2Only()
    {
        var view = CardPane.Of(Slot(1, State(CardState.NoCard)) with { Mx4sio = true });

        Assert.Equal(CardEmptyKind.NoCard, view.Empty!.Kind);
        Assert.Equal(
            ("No memory card in slot 2", "Put one in and choose Connect again. An SD card adapter (MX4SIO) there isn't a memory card."),
            (view.Empty.Card.Headline, view.Empty.Card.Detail));
        AssertNoHeading(view);
        const string Why = "Memory card 2 isn't in the PS2. Put one in and choose Connect again.";
        Assert.Equal(
            [
                new CardCommandState(CardCommand.BackUpWholeCard, "_Back up the whole card", CardTexts.BackUpWholeCardTip, false, Why),
                new CardCommandState(CardCommand.Format, "_Format…", CardTexts.FormatTip, false, Why) { StartsGroup = true },
            ],
            view.Menu);

        // MX4SIO is an adapter in slot 2: slot 1's card says nothing of it, nor slot 2's with the setting off.
        Assert.Equal("Put one in and choose Connect again.", CardPane.Of(Slot(0, State(CardState.NoCard)) with { Mx4sio = true }).Empty!.Card.Detail);
        Assert.Equal("Put one in and choose Connect again.", CardPane.Of(Slot(1, State(CardState.NoCard))).Empty!.Card.Detail);
    }

    [Fact]
    public void APlayStationCardShowsM6()
    {
        var view = CardPane.Of(Slot(1, State(CardState.PlayStation)));

        Assert.Equal(CardEmptyKind.PlayStation, view.Empty!.Kind);
        Assert.Equal(("A PlayStation memory card is in slot 2", "Loadout reads PS2 memory cards only."), (view.Empty.Card.Headline, view.Empty.Card.Detail));
        AssertNoHeading(view);
        Assert.All(view.Menu, item => Assert.Equal((false, "Memory card 2 is a PlayStation card. Loadout reads PS2 memory cards only."), (item.IsEnabled, item.Reason)));
    }

    [Fact]
    public void ACardThatIsntFormattedShowsM7WithFormatOn()
    {
        var view = CardPane.Of(Slot(1, State(CardState.NotFormatted)));

        Assert.Equal(CardEmptyKind.NotFormatted, view.Empty!.Kind);
        Assert.Equal(("Memory card 2 isn't formatted", "Format it to keep PS2 saves on it.", "Format…"), Parts(view.Empty.Card));
        AssertNoHeading(view);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.BackUpWholeCard, "_Back up the whole card", CardTexts.BackUpWholeCardTip, false, "Memory card 2 isn't formatted. Format it to keep PS2 saves on it."),
                new CardCommandState(CardCommand.Format, "_Format…", CardTexts.FormatTip, true, null) { StartsGroup = true },
            ],
            view.Menu);

        // Nothing is backed up before it is formatted, so a saves folder that can't be opened doesn't keep it from it.
        Assert.True(CardPane.Of(Slot(1, State(CardState.NotFormatted)) with { SavesFolderProblem = "Access is denied." }).Menu[1].IsEnabled);
    }

    [Fact]
    public void AMemoryCardThatCantBeReadShowsM8()
    {
        var view = CardPane.Of(Slot(1, State(CardState.CantRead, "The card didn't answer.")));

        Assert.Equal(CardEmptyKind.CantRead, view.Empty!.Kind);
        Assert.Equal(
            ("Loadout can't read memory card 2", "The card didn't answer. Take it out, put it back and choose Connect again."),
            (view.Empty.Card.Headline, view.Empty.Card.Detail));
        AssertNoHeading(view);
        Assert.Equal((false, "Loadout can't read memory card 2: The card didn't answer."), (view.Menu[0].IsEnabled, view.Menu[0].Reason));
        Assert.Equal((false, Unread), (view.Menu[1].IsEnabled, view.Menu[1].Reason));
    }

    [Fact]
    public void OplsCardOnThePs2SaysWhereItIsAndWhoSharesIt()
    {
        var input = Opl(Ready(3, 7_910, total: 8_000, facts: ImageFacts(CardKind.OplOnHdd))) with { RowTip = "SLUS_210.05_0.bin\nKingdom Hearts II and Kingdom Hearts II: Final Mix+ use it.", Use = new CardUse(true, [new CardUser(default, "Kingdom Hearts II", 0)], []) };
        var view = CardPane.Of(input);

        // Named by its game, its file in the tooltip over the games that share it, the list's row's.
        Assert.Equal(
            ("KINGDOM HEARTS II", "OPL's card on the PS2's hard disk · 3 saves · 7.7 MB free of 7.8 MB", false, "SLUS_210.05_0.bin\nKingdom Hearts II and Kingdom Hearts II: Final Mix+ use it."),
            (view.Heading, view.Line, view.LineIsWarn, view.Tip));
        Assert.Equal([CardCommand.BackUpWholeCard], view.Links.Select(link => link.Command));
        Assert.Equal([(CardCommand.BackUpWholeCard, true), (CardCommand.Format, true), (CardCommand.DeleteCard, true), (CardCommand.ShowInFiles, true)], view.Menu.Select(item => (item.Command, item.IsEnabled)));

        // Before its contents are read: where it is, its links off for a moment.
        view = CardPane.Of(Opl(null));
        Assert.Equal(("KINGDOM HEARTS II", "OPL's card on the PS2's hard disk", "SLUS_210.05_0.bin"), (view.Heading, view.Line, view.Tip));
        Assert.Equal((false, "Reading…"), (view.Links[0].IsEnabled, view.Links[0].Reason));
    }

    [Fact]
    public void OplsCardThatIsntWholeIsOnlyNamedWithEverythingOff()
    {
        var view = CardPane.Of(Opl(null) with { Missing = true });

        Assert.Equal(("KINGDOM HEARTS II", "OPL's card on the PS2's hard disk"), (view.Heading, view.Line));
        Assert.Equal((false, CardTexts.DriveNotPutRight), (view.Links[0].IsEnabled, view.Links[0].Reason));
        Assert.Equal(
            [(false, CardTexts.DriveNotPutRight), (false, CardTexts.DriveNotPutRight), (false, CardTexts.DeleteCardChangeFirst(wayOut: false))],
            view.Menu.Select(item => (item.IsEnabled, item.Reason)));
    }

    [Fact]
    public void ACardImageThatCantBeReadShowsM9WithBackUpTheWholeCard()
    {
        var view = CardPane.Of(Opl(State(CardState.CantRead, "It isn't a memory card.")));

        Assert.Equal(CardEmptyKind.CantReadImage, view.Empty!.Kind);
        Assert.Equal(
            ("Loadout can't read this card", "SLUS_210.05_0.bin isn't a memory card Loadout knows, so it changes nothing in it.", "Back up the whole card"),
            Parts(view.Empty.Card));

        // Its heading stays, with Back up the whole card on, as a card image is copied as it is: on the empty state, with the
        // menu's item, never also as the heading's link.
        Assert.Equal(("KINGDOM HEARTS II", "OPL's card on the PS2's hard disk"), (view.Heading, view.Line));
        Assert.Empty(view.Links);
        // Its tooltip says the file is kept as it is, never that PCSX2 can use it.
        Assert.Equal(new CardCommandState(CardCommand.BackUpWholeCard, "_Back up the whole card", "Copies the card's file to this PC as it is.", true, null), view.Menu[0]);
        Assert.Equal((false, Unread), (view.Menu[1].IsEnabled, view.Menu[1].Reason));
    }

    [Fact]
    public void ACardImageWhoseCheckFailedIsToldSoOnce()
    {
        var read = Ready(3, 7_910, total: 8_000, facts: ImageFacts(CardKind.OplOnHdd), readOnly: CardTexts.FilesDontAddUp);
        var view = CardPane.Of(Opl(read));

        // The toolbar under the heading says why, so the heading doesn't.
        Assert.Equal("OPL's card on the PS2's hard disk · 3 saves · 7.7 MB free of 7.8 MB", view.Line);
        var toolbar = SavePane.Of(new SavePaneInput { Kind = CardItemKind.OplOnHdd, Card = new FakeCard(OplKh2, CardKind.OplOnHdd), Read = read }).Toolbar;
        Assert.Equal((CardTexts.FilesDontAddUp, true, true), (toolbar.Middle, toolbar.MiddleIsReason, toolbar.MiddleIsWarn));
        Assert.Equal((false, CardTexts.FilesDontAddUp), (view.Menu[1].IsEnabled, view.Menu[1].Reason));
        Assert.True(view.Menu[0].IsEnabled);
    }

    // A damaged card that lists no save says so once, in its list, and what can be done; its heading gives its
    // size, never a free figure nothing can be said of. The buttons keep their reason.
    [Fact]
    public void ADamagedCardThatListsNothingSaysItOnceAndNoFreeFigure()
    {
        var read = Ready(0, 7_983, total: 8_000, facts: ImageFacts(CardKind.OplOnHdd), readOnly: CardTexts.FilesDontAddUp) with { Problem = "A write to the card was cut short." };
        Assert.Equal("OPL's card on the PS2's hard disk · 8 MB", CardPane.Of(Opl(read)).Line);
        Assert.Equal("OPL's card on the PS2's hard disk", CardPane.Of(Opl(read with { TotalKb = null })).Line);
        Assert.Equal("16 MB", CardPane.Of(Slot(0, read with { TotalKb = 16_000 })).Line);

        var toolbar = SavePane.Of(new SavePaneInput { Kind = CardItemKind.OplOnHdd, Card = new FakeCard(OplKh2, CardKind.OplOnHdd), Read = read }).Toolbar;
        Assert.Equal((null, false, false), (toolbar.Middle, toolbar.MiddleIsReason, toolbar.MiddleIsWarn));
        Assert.Equal((false, CardTexts.FilesDontAddUp), (toolbar.Right!.IsEnabled, toolbar.Right.Reason));

        // It can be deleted where Delete this card… is: OPL's card on the hard disk of a PS2 Loadout can tell.
        Assert.Equal(
            (true, false, false, false),
            (CardPane.CanDelete(new FakeCard(OplKh2, CardKind.OplOnHdd)), CardPane.CanDelete(new FakeCard(BayMcSourceless(), CardKind.OplOnHdd)), CardPane.CanDelete(new FakeCard(DriveKh2, CardKind.OplOnDrive)), CardPane.CanDelete(null)));
    }

    [Fact]
    public void OplsCardOfAPs2LoadoutCantTellIsntFormatted()
    {
        var unknown = BayMcSourceless();
        var view = CardPane.Of(Opl(Ready(3, 7_910, total: 8_000, facts: ImageFacts(CardKind.OplOnHdd))) with { Card = new FakeCard(unknown, CardKind.OplOnHdd) });

        Assert.Equal((false, CardTexts.UnknownPs2("OPL's card for Kingdom Hearts II")), (view.Menu[1].IsEnabled, view.Menu[1].Reason));
    }

    [Fact]
    public void ADrivesCardHasEjectAsTheTargetBarHasIt()
    {
        const string Tip = "Makes sure everything is on the drive and ejects it, as Windows' Eject does, so it can be pulled out.";
        var input = new CardPaneInput
        {
            Kind = CardItemKind.OplOnDrive,
            Name = "Kingdom Hearts II",
            Card = new FakeCard(DriveKh2, CardKind.OplOnDrive),
            Read = Ready(3, 7_910, total: 8_000, facts: ImageFacts(CardKind.OplOnDrive)),
            CardName = Kh2Card,
            Drive = Usb,
            FileName = Kh2Card + ".bin",
            CanEject = true,
            EjectTip = Tip,
        };
        var view = CardPane.Of(input);

        Assert.Equal("OPL's card on USBSTICK (X:) · 3 saves · 7.7 MB free of 7.8 MB", view.Line);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.BackUpWholeCard, "Back up the _whole card", CardTexts.BackUpWholeCardTip, true, null),
                new CardCommandState(CardCommand.Eject, "_Eject", Tip, true, null),
            ],
            view.Links);
        Assert.Equal([CardCommand.BackUpWholeCard, CardCommand.Format, CardCommand.Eject], view.Menu.Select(item => item.Command));
        Assert.Equal("_Eject", view.Menu[2].Label);

        // Off while Loadout writes to the drive, the tooltip saying why, under the menu's item too.
        const string Busy = "Loadout is writing to X:. Eject once it has finished.";
        view = CardPane.Of(input with { CanEject = false, EjectTip = Busy });
        Assert.Equal(new CardCommandState(CardCommand.Eject, "_Eject", Busy, false, Busy), view.Links[1]);
        Assert.Equal(new CardCommandState(CardCommand.Eject, "_Eject", Busy, false, Busy), view.Menu[2]);

        // Eject stays while the card is read, and while it can't be (M9 has Back up the whole card on its empty state alone).
        Assert.Equal([CardCommand.BackUpWholeCard, CardCommand.Eject], CardPane.Of(input with { Read = null }).Links.Select(link => link.Command));
        Assert.Equal([CardCommand.Eject], CardPane.Of(input with { Read = State(CardState.CantRead, "Bad.") }).Links.Select(link => link.Command));
    }

    [Fact]
    public void APcsx2CardSaysItsSlotAndWhilePcsx2RunsWarnsInstead()
    {
        var input = Pcsx2(Ready(3, 7_422, total: 8_000, facts: ImageFacts(CardKind.Pcsx2File)));
        var view = CardPane.Of(input);
        Assert.Equal(("MCD001", "PCSX2's card in slot 1 · 3 saves · 7.2 MB free of 7.8 MB", false), (view.Heading, view.Line, view.LineIsWarn));
        Assert.True(view.Menu[1].IsEnabled);

        view = CardPane.Of(input with { Read = input.Read! with { ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true } });
        Assert.Equal(("PCSX2 is running, so Loadout only reads the cards in its slots. Save your game and close PCSX2 to change this one.", true), (view.Line, view.LineIsWarn));
        Assert.Equal((false, CardTexts.Pcsx2Running), (view.Menu[1].IsEnabled, view.Menu[1].Reason));

        // A card in no slot is changed while PCSX2 runs, so it keeps its own line, and Format… is on.
        var free = CardPane.Of(input with { SlotText = "Not in a slot" });
        Assert.Equal((false, true), (free.LineIsWarn, free.Menu[1].IsEnabled));
        Assert.DoesNotContain("PCSX2 is running", free.Line, StringComparison.Ordinal);

        // Backing it up only reads it, so it stays on.
        Assert.True(view.Links[0].IsEnabled);
    }

    [Fact]
    public void APcsx2CardsSlotStateIsItsReadsNotTheListings()
    {
        // PCSX2's slots changed since the list was read. The card's own read, which asks
        // PCSX2's settings again, is what the pane goes by, as the toolbar does, so the two agree.
        var input = Pcsx2(Ready(3, 7_422, total: 8_000, facts: ImageFacts(CardKind.Pcsx2File)));

        // Listed in a slot ("Slot 1"), read in none: its own line, and Format… on.
        var free = CardPane.Of(input);
        Assert.Equal(("PCSX2's card in slot 1 · 3 saves · 7.2 MB free of 7.8 MB", false, true), (free.Line, free.LineIsWarn, free.Menu[1].IsEnabled));

        // Listed in no slot, read in one: M12's line, and Format… off with its reason.
        var held = CardPane.Of(input with { SlotText = "Not in a slot", Read = input.Read! with { ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true } });
        Assert.Equal(("PCSX2 is running, so Loadout only reads the cards in its slots. Save your game and close PCSX2 to change this one.", true), (held.Line, held.LineIsWarn));
        Assert.Equal((false, CardTexts.Pcsx2Running), (held.Menu[1].IsEnabled, held.Menu[1].Reason));
    }

    [Theory]
    [InlineData(CardTexts.FilesDontAddUp)]
    [InlineData(CardTexts.MultiInstall)]
    public void ACardPcsx2HoldsOffersNoFormatWhateverOtherReasonItsReadHas(string reason)
    {
        // A lasting reason comes before PCSX2's in the read's reason, so that PCSX2 holds
        // the card is a fact of its own: M12's line shows and Format… is off with M12's reason.
        var input = Pcsx2(Ready(3, 7_422, total: 8_000, facts: ImageFacts(CardKind.Pcsx2File), readOnly: reason) with { Pcsx2Holds = true });
        var held = CardPane.Of(input);

        Assert.Equal((CardTexts.Pcsx2RunningLine, true), (held.Line, held.LineIsWarn));
        Assert.Equal((CardCommand.Format, false, CardTexts.Pcsx2Running), (held.Menu[1].Command, held.Menu[1].IsEnabled, held.Menu[1].Reason));

        // PCSX2 closed, or the card in no slot: its own line again.
        var free = CardPane.Of(input with { Read = input.Read! with { Pcsx2Holds = false } });
        Assert.Equal(("PCSX2's card in slot 1 · 3 saves · 7.2 MB free of 7.8 MB", false), (free.Line, free.LineIsWarn));
        Assert.NotEqual(CardTexts.Pcsx2Running, free.Menu[1].Reason);

        // A card file that isn't a card, or that can't be read now, is never offered Format… either while PCSX2 holds it.
        foreach (var state in new[] { CardState.NotFormatted, CardState.CantRead })
        {
            var view = CardPane.Of(Pcsx2(State(state, state == CardState.CantRead ? "Bad." : null) with { Pcsx2Holds = true }));
            Assert.Equal((false, CardTexts.Pcsx2Running), (view.Menu[1].IsEnabled, view.Menu[1].Reason));
        }
    }

    [Fact]
    public void APcsx2FolderCardIsOnlyNamedUntilItCanBeRead()
    {
        var view = CardPane.Of(new CardPaneInput { Kind = CardItemKind.Pcsx2, Name = "Mcd002", SlotText = "Folder card · slot 2" });

        Assert.Equal(("MCD002", "PCSX2's folder card in slot 2"), (view.Heading, view.Line));
        Assert.Empty(view.Links);
        Assert.Empty(view.Menu);
        Assert.Null(view.Empty);
    }

    [Fact]
    public void APcsx2FolderCardThatIsntFormattedOffersFormat()
    {
        // PCSX2 makes a folder card unformatted, and a format makes it one PCSX2 loads.
        var view = CardPane.Of(new CardPaneInput
        {
            Kind = CardItemKind.Pcsx2,
            Name = "Mcd002",
            Card = new FakeCard(new CardSource(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002"), CardKind.Pcsx2Folder),
            Read = State(CardState.NotFormatted),
            SlotText = "Folder card · slot 2",
            FileName = "Mcd002",
        });

        Assert.Equal(("MCD002", "PCSX2's folder card in slot 2"), (view.Heading, view.Line));
        Assert.Equal(CardEmptyKind.NotFormatted, view.Empty!.Kind);
        Assert.Equal(("PCSX2's Mcd002 isn't formatted", "Format it to keep PS2 saves on it."), (view.Empty.Card.Headline, view.Empty.Card.Detail));
        Assert.Equal(["Format…"], view.Empty.Card.Buttons);
        Assert.Equal((CardCommand.Format, true), (view.Menu[1].Command, view.Menu[1].IsEnabled));
    }

    // Where the rules keep Format… off, the page says why in place of "Format it…": the button's tooltip and the right-click menu alone had it.
    [Fact]
    public void WhyACardCantBeFormattedStandsUnderIt()
    {
        var held = CardPane.Of(Pcsx2(State(CardState.NotFormatted) with { Pcsx2Holds = true }));
        Assert.False(held.Menu[1].IsEnabled);
        Assert.Equal(("PCSX2's Mcd001 isn't formatted", held.Menu[1].Reason, "Format…"), Parts(held.Empty!.Card));

        // Free HDBoot starts OPL from either memory card, and Loadout Bay is only in OPL's Apps: not from one that isn't formatted.
        var ps2 = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|mc?:/BOOT/OPNPS2LD.ELF")), FileOf("hdd0:+OPL/conf_opl.cfg", "app_mode=1\r\n"))
            with { Apps = [BayInApps()], Card2 = true };
        var slot = Slot(1, State(CardState.NotFormatted)) with { Setup = ps2 };
        var view = CardPane.Of(slot);
        Assert.Equal(("Memory card 2 isn't formatted", "Format it to keep PS2 saves on it.", "Format…"), Parts(view.Empty!.Card));
        Assert.True(view.Menu[1].IsEnabled);

        // Another card stood in the slot when PS2 Setup read it: what it found there comes first.
        slot = slot with { Setup = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "marker=mc1:/OPENTUNA\n", FileOf(FreeHdBootCnf, "CNF_version = 1\r\n")) with { Card2 = true } };
        view = CardPane.Of(slot);
        Assert.False(view.Menu[1].IsEnabled);
        Assert.Equal(("Memory card 2 isn't formatted", view.Menu[1].Reason, "Format…"), Parts(view.Empty!.Card));

        // Not while it only waits for a job.
        Assert.Equal("Format it to keep PS2 saves on it.", CardPane.Of(slot with { Busy = "PS2 Setup is busy." }).Empty!.Card.Detail);
    }

    [Fact]
    public void APcsx2CardFileThatIsntFormattedOffersFormat()
    {
        // G15: a card file of erased bytes, as PCSX2 makes a new card, is M7 with Format…, not M9.
        var view = CardPane.Of(Pcsx2(State(CardState.NotFormatted)));

        Assert.Equal(CardEmptyKind.NotFormatted, view.Empty!.Kind);
        Assert.Equal(("PCSX2's Mcd001 isn't formatted", "Format it to keep PS2 saves on it.", "Format…"), Parts(view.Empty.Card));
        Assert.Equal((CardCommand.Format, true), (view.Menu[1].Command, view.Menu[1].IsEnabled));
    }

    [Fact]
    public void APcsx2CardReadWhilePcsx2WroteItCantBeReadRightNow()
    {
        // G1: neither M9's "isn't a memory card Loadout knows" nor its Back up the whole card for a read PCSX2 was writing.
        var view = CardPane.Of(Pcsx2(State(CardState.CantRead, CardTexts.Pcsx2WritingIt) with { ForNow = true, ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true }));

        // With its own button to read it again, as F5 does.
        Assert.Equal(CardEmptyKind.CantReadNow, view.Empty!.Kind);
        Assert.Equal(
            ("Loadout can't read this card right now", "PCSX2 was saving to this card as Loadout read it.", "Read it again"),
            (view.Empty.Card.Headline, view.Empty.Card.Detail, string.Join("|", view.Empty.Card.Buttons)));
        Assert.Equal(("MCD001", "PCSX2's card in slot 1"), (view.Heading, view.Line));
    }

    [Fact]
    public void AFolderCardPcsx2HoldsWhileItRunsSaysSoOnceWithEveryWriteOffForM12sReason()
    {
        // No rows of errors, one empty state that says PCSX2 is using it, and its whole-card backup and Format…
        // off with M12's reason, as PCSX2 holds its files.
        var read = State(CardState.CantRead, CardTexts.Pcsx2UsingCard) with { InUse = true, ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true };
        var view = CardPane.Of(Pcsx2(read) with
        {
            Name = "Mcd002",
            Card = new FakeCard(Mcd001 with { Name = "Mcd002" }, CardKind.Pcsx2Folder),
            SlotText = "Folder card · slot 2",
            FileName = "Mcd002",
        });

        Assert.Equal(CardEmptyKind.CantRead, view.Empty!.Kind);
        Assert.Equal(
            ("PCSX2 is using this card while it runs", "Save your game and close PCSX2 to see its saves.", string.Empty),
            (view.Empty.Card.Headline, view.Empty.Card.Detail, string.Join("|", view.Empty.Card.Buttons)));
        Assert.Equal(
            [(CardCommand.BackUpWholeCard, false, CardTexts.Pcsx2Running), (CardCommand.Format, false, CardTexts.Pcsx2Running)],
            view.Menu.Select(item => (item.Command, item.IsEnabled, item.Reason)));
        Assert.Equal((false, CardTexts.Pcsx2Running), (view.Links[0].IsEnabled, view.Links[0].Reason));
    }

    [Fact]
    public void ACardThatIsAFileOrFolderOnThisPcHasShowInFolderLastInItsMenu()
    {
        // A read, so it is on while a job runs, while PCSX2 holds the card, before the card is read and when
        // it can't be; in the right-click menu alone, never a link of the heading.
        var show = new CardCommandState(CardCommand.ShowInFolder, "_Show in folder", "Opens it in File Explorer.", true, null);
        var file = Pcsx2(Ready(3, 7_422, total: 8_000, facts: ImageFacts(CardKind.Pcsx2File))) with { Path = Mcd001.Key, RowTip = Mcd001.Key };
        var folder = file with { Card = new FakeCard(Mcd001, CardKind.Pcsx2Folder), SlotText = "Folder card · slot 2", Path = @"C:\PCSX2\memcards\Mcd002" };
        var drive = file with { Kind = CardItemKind.OplOnDrive, Card = new FakeCard(DriveKh2, CardKind.OplOnDrive), Drive = Usb, Path = @"X:\VMC\" + Kh2Card + ".bin", CanEject = true, EjectTip = "Ejects it.", WayOut = true };

        foreach (var input in new[] { file, folder, drive })
        {
            CardRead?[] reads = [input.Read, null, State(CardState.CantRead, "Bad."), State(CardState.NotFormatted), input.Read! with { ReadOnlyReason = CardTexts.Pcsx2Running, Pcsx2Holds = true }];
            foreach (var view in reads.SelectMany(read => new[] { input with { Read = read }, input with { Read = read, Busy = CardTexts.WaitForPage, SavesFolderProblem = "No folder." } }).Select(CardPane.Of))
            {
                Assert.Equal(show, view.Menu[^1]);
                Assert.Single(view.Menu, item => item.Command == CardCommand.ShowInFolder);
                Assert.DoesNotContain(view.Links, link => link.Command == CardCommand.ShowInFolder);

                // The heading's tooltip is the row's, the path in it, whatever state the card is in.
                Assert.Equal(Mcd001.Key, view.Tip);
            }
        }

        // Without a path (a drive's card only a record names), and never on a card of the PS2, even were one given.
        Assert.DoesNotContain(CardPane.Of(drive with { Path = null, Missing = true, Read = null }).Menu, item => item.Command == CardCommand.ShowInFolder);
        Assert.DoesNotContain(CardPane.Of(Opl(null) with { Path = @"C:\x.bin" }).Menu, item => item.Command == CardCommand.ShowInFolder);
        Assert.DoesNotContain(CardPane.Of(Slot(0, Ready(2, 3_412, 8_000)) with { Path = @"C:\x.bin" }).Menu, item => item.Command == CardCommand.ShowInFolder);
    }

    [Fact]
    public void BackupsOnThisPcSaysWhatItHoldsAndWhere()
    {
        var view = CardPane.Of(Backups(new SaveBackupTotals(34, 61, 13_002_342)));

        Assert.Equal(("BACKUPS ON THIS PC", @"34 saves · 61 backups · 12.4 MB in Documents\PS2 Saves"), (view.Heading, view.Line));

        // It counts the whole-card backups too, saying when it holds no save's.
        Assert.Equal(@"No save backups yet · 1 whole card, 8.2 MB in Documents\PS2 Saves", CardPane.Of(Backups(new SaveBackupTotals(0, 0, 8_600_000)) with { WholeCards = 1 }).Line);
        Assert.Equal(@"34 saves · 61 backups · 2 whole cards · 12.4 MB in Documents\PS2 Saves", CardPane.Of(Backups(new SaveBackupTotals(34, 61, 13_002_342)) with { WholeCards = 2 }).Line);
        Assert.Equal(new CardCommandState(CardCommand.OpenFolder, "_Open the folder", "Opens it in File Explorer.", true, null), Assert.Single(view.Links));
        Assert.Null(view.Empty);
        Assert.Empty(view.Menu);

        // While it is read.
        view = CardPane.Of(Backups(null));
        Assert.Equal(("BACKUPS ON THIS PC", "Reading…"), (view.Heading, view.Line));
        Assert.Equal((false, "Reading…"), (view.Links[0].IsEnabled, view.Links[0].Reason));
    }

    [Fact]
    public void AWholeCardBackupThatDoesntReadSaysSoUnderItsHeading()
    {
        var record = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\Memory card 1 · 2026-11-27 14.05.ps2", "Memory card 1", Made, 0, WholeCardReason.BeforeFormat, CardSource.OfSlot("c0ffee", 0), null);
        var input = new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Memory card 1, 27 Nov 2026", WholeCard = record, FolderShown = @"Documents\PS2 Saves" };

        var view = CardPane.Of(input with { Read = State(CardState.CantRead, "It isn't a PS2 memory card.") });

        Assert.Equal("MEMORY CARD 1, 27 NOV 2026", view.Heading);
        Assert.Equal(CardEmptyKind.CantReadBackup, view.Empty!.Kind);
        Assert.Equal(
            ("Loadout can't read this backup", "It isn't a PS2 memory card. Its saves can't be listed or copied from it.", string.Empty),
            Parts(view.Empty.Card));
        Assert.Equal([CardCommand.ShowInFolder, CardCommand.DeleteThisBackup], view.Links.Select(link => link.Command));

        // Read, or not read yet: no empty state.
        Assert.Null(CardPane.Of(input).Empty);
        Assert.Null(CardPane.Of(input with { Read = Ready(2, 7_000, 8_000) }).Empty);
    }

    [Fact]
    public void ARawWholeCardBackupSaysItsSavesCantBeListedAndNeverThatPcsx2CanOpenIt()
    {
        // The raw file of a card that wasn't one, kept as it was. Show in folder is its empty state's
        // button, so not a heading link too; its menu keeps it.
        var record = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\OPL SLUS_210.05_0 · 2026-11-27 14.05.bin", "Kingdom Hearts II", Made, 0, WholeCardReason.Asked, OplKh2, null);
        var input = new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Kingdom Hearts II, 27 Nov 2026", WholeCard = record, Read = State(CardState.CantRead, "It isn't a PS2 memory card.") };
        var view = CardPane.Of(input);

        Assert.Equal(CardEmptyKind.RawBackup, view.Empty!.Kind);
        Assert.Equal(("Loadout can't list the saves in this backup", "It's a copy of the card's file as it was.", "Show in folder"), Parts(view.Empty.Card));
        Assert.Equal("A backup of the whole card, made 27 Nov 2026, 14:05", view.Line);
        Assert.Equal([CardCommand.PutCardBack, CardCommand.DeleteThisBackup], view.Links.Select(link => link.Command));
        Assert.Equal([CardCommand.PutCardBack, CardCommand.ShowInFolder, CardCommand.DeleteThisBackup], view.Menu.Select(item => item.Command));
        Assert.DoesNotContain("PCSX2", view.Line + view.Tip + view.Empty.Card.Headline + view.Empty.Card.Detail + string.Concat(view.Menu.Select(item => item.Tip)), StringComparison.Ordinal);

        // While it is read: no empty state yet, and no count of saves it can't know. One that reads as a card lists its saves.
        var reading = CardPane.Of(input with { Read = null });
        Assert.Equal(("A backup of the whole card, made 27 Nov 2026, 14:05", null), (reading.Line, reading.Empty));
        Assert.Equal([CardCommand.PutCardBack, CardCommand.ShowInFolder, CardCommand.DeleteThisBackup], reading.Links.Select(link => link.Command));
        var reads = CardPane.Of(input with { WholeCard = record with { Saves = 3 }, Read = Ready(3, 7_000, 8_000) });
        Assert.Equal(("A backup of the whole card, made 27 Nov 2026, 14:05 · 3 saves", null), (reads.Line, reads.Empty));
    }

    // A card whose check fails and that lists no save isn't said to have had none; one recorded
    // before that was kept is told by its read.
    [Fact]
    public void ABackupOfACardThatCouldntBeListedHasNoCount()
    {
        const string Line = "A backup of the whole card, made 27 Nov 2026, 14:05 before deleting it";
        var record = new WholeCardRecord(@"C:\w.ps2", "Bionicle", Made, 0, WholeCardReason.BeforeDelete, OplKh2, null);
        var input = new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Bionicle, 27 Nov 2026", WholeCard = record with { Unlisted = true } };
        var damaged = Ready(0, 7_000, 8_000) with { Problem = "A write to the card was cut short." };

        Assert.Equal(Line, CardPane.Of(input).Line);
        Assert.Equal(Line, CardPane.Of(input with { WholeCard = record, Read = damaged }).Line);
        Assert.Equal(Line + " · 0 saves", CardPane.Of(input with { WholeCard = record, Read = Ready(0, 7_000, 8_000) }).Line);
        Assert.Equal(Line + " · 2 saves", CardPane.Of(input with { WholeCard = record with { Saves = 2 }, Read = Ready(2, 7_000, 8_000) with { Problem = "A write to the card was cut short." } }).Line);
    }

    [Fact]
    public void NoBackupsYetLeavesM23sTextToTheSaveListUnderItsHeading()
    {
        var view = CardPane.Of(Backups(new SaveBackupTotals(0, 0, 0)));

        // C16-7: the save list's empty text says it (SaveList.EmptyText), so it never shows twice.
        Assert.Null(view.Empty);
        Assert.Equal(("BACKUPS ON THIS PC", @"0 saves · 0 backups · 0 KB in Documents\PS2 Saves"), (view.Heading, view.Line));
        Assert.True(Assert.Single(view.Links).IsEnabled);
    }

    [Fact]
    public void ASavesFolderThatCantBeOpenedShowsM20AndTurnsOffWhatBacksUpFirst()
    {
        var view = CardPane.Of(Backups(null) with { SavesFolderProblem = @"Access to the path 'D:\Saves' is denied." });

        Assert.Equal(CardEmptyKind.NoSavesFolder, view.Empty!.Kind);
        Assert.Equal(
            ("Loadout can't open the saves backups folder", @"Access to the path 'D:\Saves' is denied. Choose another in Settings.", "Settings"),
            Parts(view.Empty.Card));
        AssertNoHeading(view);

        // On a card: Back up the whole card and Format…, which back up first, are off with M20's reason.
        var card = CardPane.Of(Slot(0, Ready(12, 3_412, total: null)) with { SavesFolderProblem = "Access is denied." });
        Assert.Equal((false, CardTexts.NoSavesFolder), (card.Links[0].IsEnabled, card.Links[0].Reason));
        Assert.All(card.Menu, item => Assert.Equal((false, CardTexts.NoSavesFolder), (item.IsEnabled, item.Reason)));

        // A rule's refusal comes first.
        var fmcb = Ready(12, 3_412, total: null, facts: MemoryFacts(0, ["FreeMcBoot"], ("SYS-CONF", ["FREEMCB.CNF"])));
        Assert.Equal(Startup, CardPane.Of(Slot(0, fmcb) with { SavesFolderProblem = "Access is denied." }).Menu[1].Reason);
    }

    [Fact]
    public void AWholeCardBackupHasItsLineAndShowInFolderAndDeleteThisBackup()
    {
        var record = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\Memory card 1 · 2026-11-27 14.05.ps2", "Memory card 1", Made, 12, WholeCardReason.BeforeFormat, CardSource.OfSlot("c0ffee", 0), null);
        var view = CardPane.Of(new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Memory card 1, 27 Nov 2026", WholeCard = record, RowTip = record.File });

        // Its heading's tooltip gives its file's full path, as its row's does.
        Assert.Equal(
            ("MEMORY CARD 1, 27 NOV 2026", "A backup of the whole card, made 27 Nov 2026, 14:05 before formatting · 12 saves", record.File),
            (view.Heading, view.Line, view.Tip));
        Assert.Equal(
            [
                new CardCommandState(CardCommand.ShowInFolder, "_Show in folder", "Opens it in File Explorer.", true, null),
                new CardCommandState(CardCommand.DeleteThisBackup, "_Delete this backup…", null, true, null),
            ],
            view.Links);
        Assert.Equal(
            [
                new CardCommandState(CardCommand.ShowInFolder, "_Show in folder", "Opens it in File Explorer.", true, null),
                new CardCommandState(CardCommand.DeleteThisBackup, "_Delete this backup…", null, true, null),
            ],
            view.Menu);
        Assert.Null(view.Empty);
    }

    [Fact]
    public void ShowAllNeverSharesAnAccessKeyWithACardsHeadingLinksWhenItsChangeDidntFinish()
    {
        // "Show a_ll" took L, which a memory card's "_Leave it as it is…" has.
        foreach (var pane in new[]
        {
            CardPane.Of(Slot(0, Ready(2, 3_412, 8_000)) with { WayOut = true }),
            CardPane.Of(Opl(Ready(1, 7_000, 8_000, ImageFacts(CardKind.OplOnHdd), CardTexts.DriveNotPutRight)) with { WayOut = true }),
        })
        {
            List<string> labels = [.. pane.Links.Select(link => link.Label), CardTexts.ShowAllLink, CardTexts.ShowTheBackupsButton];
            var keys = labels.Select(QuestionKeys.Of).OfType<char>().ToList();
            Assert.True(keys.Count == keys.Distinct().Count(), string.Join(" | ", labels));
        }
    }

    [Fact]
    public void AChangeThatDidntFinishOffersItsWayOutAtTheCard()
    {
        // C17-4: OPL's card only read for a change that didn't finish, with a way out: Use the card as it is….
        var use = new CardCommandState(CardCommand.WayOut, CardTexts.UseAsItIsLink, CardTexts.UseAsItIsTip, true, null);
        var opl = CardPane.Of(Opl(Ready(1, 7_000, 8_000, ImageFacts(CardKind.OplOnHdd), CardTexts.DriveNotPutRight)) with { WayOut = true });
        Assert.Contains(use, opl.Links);
        Assert.Contains(use, opl.Menu);

        // The card a cut write left out of OPL's folder (C15-3) has it too.
        Assert.Contains(use, CardPane.Of(Opl(null) with { Missing = true, WayOut = true }).Links);

        // A memory card's change whose record waits: Leave it as it is…, also while the card isn't in its slot.
        var leave = new CardCommandState(CardCommand.WayOut, CardTexts.LeaveAsItIsLink, CardTexts.LeaveAsItIsTip, true, null);
        var card = CardPane.Of(Slot(0, Ready(2, 3_412, 8_000)) with { WayOut = true });
        Assert.Contains(leave, card.Links);
        Assert.Contains(leave, card.Menu);
        Assert.Contains(leave, CardPane.Of(Slot(0, State(CardState.NoCard)) with { WayOut = true }).Menu);

        // Off while PS2 Setup runs something; none without a way out.
        Assert.Contains(leave with { IsEnabled = false, Reason = CardTexts.WaitForPage }, CardPane.Of(Slot(0, Ready(2, 3_412, 8_000)) with { WayOut = true, Busy = CardTexts.WaitForPage }).Menu);
        Assert.DoesNotContain(CardPane.Of(Slot(0, Ready(2, 3_412, 8_000))).Menu, item => item.Command == CardCommand.WayOut);
        Assert.DoesNotContain(CardPane.Of(Opl(Ready(1, 7_000, 8_000, ImageFacts(CardKind.OplOnHdd)))).Links, link => link.Command == CardCommand.WayOut);
    }

    [Fact]
    public void WhilePs2SetupRunsSomethingTheCardsChangesAreOffWithWhyAndTheRestStaysOn()
    {
        // A memory card: Back up the whole card and Format… off with why, link and menu alike.
        var card = CardPane.Of(Slot(0, Ready(2, 3_412, 8_000)) with { Busy = CardTexts.WaitForPage });
        Assert.Equal((false, CardTexts.WaitForPage), (Assert.Single(card.Links).IsEnabled, card.Links[0].Reason));
        Assert.All(card.Menu, item => Assert.Equal((false, CardTexts.WaitForPage), (item.IsEnabled, item.Reason)));

        // A drive's card keeps Eject as its drive allows it.
        var drive = CardPane.Of(Opl(Ready(1, 7_000, 8_000, ImageFacts(CardKind.OplOnDrive))) with
        {
            Kind = CardItemKind.OplOnDrive,
            Card = new FakeCard(DriveKh2, CardKind.OplOnDrive),
            Drive = Usb,
            CanEject = true,
            EjectTip = "Ejects it.",
            Busy = CardTexts.WaitForPage,
        });
        Assert.Equal(
            [(CardCommand.BackUpWholeCard, false), (CardCommand.Format, false), (CardCommand.Eject, true)],
            drive.Menu.Select(item => (item.Command, item.IsEnabled)));

        // A whole-card backup: Delete this backup… off, Show in folder on; Backups on this PC: Open the folder on.
        var record = new WholeCardRecord(@"C:\PS2 Saves\Whole cards\Memory card 1 · 2026-11-27 14.05.ps2", "Memory card 1", Made, 12, WholeCardReason.Asked, CardSource.OfSlot("c0ffee", 0), null);
        var whole = CardPane.Of(new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Memory card 1, 27 Nov 2026", WholeCard = record, Busy = CardTexts.WaitForPage });
        Assert.Equal([(CardCommand.ShowInFolder, true, (string?)null), (CardCommand.DeleteThisBackup, false, CardTexts.WaitForPage)], whole.Links.Select(link => (link.Command, link.IsEnabled, link.Reason)));
        Assert.True(Assert.Single(CardPane.Of(Backups(new SaveBackupTotals(3, 5, 1_000)) with { Busy = CardTexts.WaitForPage }).Links).IsEnabled);

        // Once it is done, as before; Format…'s verdict is the one the menu judges by.
        Assert.All(CardPane.Of(Slot(0, Ready(2, 3_412, 8_000))).Menu, item => Assert.True(item.IsEnabled));
        Assert.Null(CardPane.FormatVerdictOf(Slot(0, Ready(2, 3_412, 8_000)))!.Refusal);
        Assert.Null(CardPane.FormatVerdictOf(Slot(0, null)));
    }

    private static (string Headline, string Detail, string Buttons) Parts(SetupCard card) => (card.Headline, card.Detail, string.Join('|', card.Buttons));

    private static void AssertNoHeading(CardPaneView view)
    {
        Assert.Equal((string.Empty, string.Empty, null), (view.Heading, view.Line, view.Tip));
        Assert.Empty(view.Links);
    }

    // Memory card 1 (slot 0) or 2, as read, of a PS2 with a console key and OPL's partition.
    private static CardPaneInput Slot(int slot, CardRead? read) => new()
    {
        Kind = CardItemKind.MemoryCard,
        Name = "Memory card " + (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        Slot = slot,
        Card = new FakeCard(CardSource.OfSlot("c0ffee", slot), CardKind.Ps2Slot),
        Read = read is { State: CardState.Ready, Facts: null } ? read with { Facts = MemoryFacts(slot, []) } : read,
        Setup = Snapshot(PlusOplInfo),
        FolderShown = @"Documents\PS2 Saves",
    };

    private static CardPaneInput Opl(CardRead? read) => new()
    {
        Kind = CardItemKind.OplOnHdd,
        Name = "Kingdom Hearts II",
        Card = new FakeCard(OplKh2, CardKind.OplOnHdd),
        Read = read,
        CardName = Kh2Card,
        FileName = Kh2Card + ".bin",
        RowTip = Kh2Card + ".bin",
    };

    private static CardPaneInput Pcsx2(CardRead? read) => new()
    {
        Kind = CardItemKind.Pcsx2,
        Name = "Mcd001",
        Card = new FakeCard(Mcd001, CardKind.Pcsx2File),
        Read = read,
        SlotText = "Slot 1",
        FileName = "Mcd001.ps2",
    };

    private static CardPaneInput Backups(SaveBackupTotals? totals) => new()
    {
        Kind = CardItemKind.Backups,
        Name = "Backups on this PC",
        Totals = totals,
        FolderShown = @"Documents\PS2 Saves",
    };

    // OPL's card on the hard disk of a PS2 that gives no console key.
    private static CardSource BayMcSourceless() => Loadout.Bay.BayMemoryCards.SourceOf(null, Kh2Card, "Kingdom Hearts II");

    // A card read with this many saves, its free room and size in KB.
    private static CardRead Ready(int saves, int? free, int? total, CardFacts? facts = null, string? readOnly = null) => new(
        CardState.Ready,
        free,
        total,
        [.. Enumerable.Range(0, saves).Select(n => new SaveRow("BASLUS-2000" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "SAVE", null, 10, null, [], null))],
        facts,
        readOnly,
        null);

    private static CardRead State(CardState state, string? problem = null) => new(state, null, null, [], null, null, problem);

    private static CardFacts MemoryFacts(int slot, IReadOnlyList<string> launchers, params (string Folder, string[] Files)[] folders) =>
        MemoryFacts(slot, launchers, multiInstall: false, folders);

    private static CardFacts MemoryFacts(int slot, IReadOnlyList<string> launchers, bool multiInstall, params (string Folder, string[] Files)[] folders) => new(
        CardKind.Ps2Slot,
        slot,
        folders.ToDictionary(folder => folder.Folder, folder => (IReadOnlyList<string>)folder.Files, StringComparer.Ordinal),
        [],
        [],
        [],
        launchers,
        multiInstall);

    private static CardFacts ImageFacts(CardKind kind) => new(kind, null, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal), [], [], [], [], false);

    /// <summary>A card that is only named: the side never reads or changes it.</summary>
    private sealed class FakeCard(CardSource source, CardKind kind) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct) => throw new NotSupportedException();

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
