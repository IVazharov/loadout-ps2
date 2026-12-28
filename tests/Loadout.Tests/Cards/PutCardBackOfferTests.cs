using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Where a whole-card backup offers Put it back…: on one of OPL's card on the PS2's
/// hard disk, whatever made it, for as long as that PS2 is connected and has no card of its name; off with why while that can't be told.
/// </summary>
public sealed class PutCardBackOfferTests
{
    private const string Console = "c0ffee";

    private static readonly CardSource OplKh2 = BayMemoryCards.SourceOf(Console, "SLUS_210.05_0", "Kingdom Hearts II");

    private static readonly CardCommandState Offered = new(
        CardCommand.PutCardBack, "Put it _back…", "Puts this card back on the PS2's hard disk, as it was when it was backed up. The backup stays on this PC.", true, null);

    [Fact]
    public void ABackupWhoseCardIsntOnThePs2OffersItFirst()
    {
        foreach (var reason in Enum.GetValues<WholeCardReason>())
        {
            var view = CardPane.Of(Input(Record(reason: reason)));

            Assert.Equal(Offered, view.Links[0]);
            Assert.Equal(Offered, view.Menu[0]);
            Assert.Equal([CardCommand.PutCardBack, CardCommand.ShowInFolder, CardCommand.DeleteThisBackup], view.Links.Select(link => link.Command));
            Assert.Equal([CardCommand.PutCardBack, CardCommand.ShowInFolder, CardCommand.DeleteThisBackup], view.Menu.Select(item => item.Command));
            Assert.True(CardPane.IsGone(Input(Record(reason: reason))));
        }

        // The raw file of one that wasn't a card: its Show in folder is the empty state's button.
        var raw = CardPane.Of(Input(Record(file: @"C:\w.bin")) with { Read = new CardRead(CardState.CantRead, null, null, [], null, null, "It isn't a PS2 memory card.") });
        Assert.Equal([CardCommand.PutCardBack, CardCommand.DeleteThisBackup], raw.Links.Select(link => link.Command));
        Assert.Equal(Offered, raw.Menu[0]);
    }

    [Fact]
    public void ACardThatIsThereOrAnotherKindOfCardHasNone()
    {
        // The card is there, or one Put it back would refuse for, as its name differs in case alone.
        Hidden(Input(Record(), new OplCardShown("SLUS_210.05_0", 8 << 20, null)));
        Hidden(Input(Record(), new OplCardShown("slus_210.05_0", 8 << 20, null)));

        // Refused for good, whatever is listed.
        Hidden(Input(Record()) with { PutBackRefused = true }, gone: true);
        Hidden(Input(Record()) with { PutBackRefused = true, OplCards = null });

        foreach (var source in new[]
        {
            CardSource.OfSlot(Console, 0), CardSource.OfSlot(null, 0), CardSource.Unknown, BayMemoryCards.SourceOf(null, "SLUS_210.05_0", "Kingdom Hearts II"),
            new CardSource(CardSourceKind.OplOnDrive, "x|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)"),
            new CardSource(CardSourceKind.Pcsx2, @"C:\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"),
        })
        {
            Hidden(Input(Record(source: source)));
        }

        static void Hidden(CardPaneInput input, bool gone = false)
        {
            var view = CardPane.Of(input);
            Assert.DoesNotContain(CardCommand.PutCardBack, view.Links.Concat(view.Menu).Select(command => command.Command));
            Assert.Equal(gone, CardPane.IsGone(input));
        }
    }

    [Fact]
    public void ItIsOffWithWhyWhileItCantBeToldOrDone()
    {
        const string Connect = "Connect first to the PS2 this card is from.";

        // Not connected, or the cards not listed; another PS2, with or without a card of the name; a PS2 that gives no key.
        var other = Record(source: BayMemoryCards.SourceOf("beef", "SLUS_210.05_0", "Kingdom Hearts II"));
        Off(Connect, Input(Record()) with { OplCards = null }, gone: false);
        Off(Connect, Input(other), gone: false);
        Off(Connect, Input(other, new OplCardShown("SLUS_210.05_0", 8 << 20, null)), gone: false);
        Off(Connect, Input(Record()) with { OplCards = new OplCardsHere(null, []) }, gone: false);

        Off(OplHddCard.TooOld, Input(Record()) with { Ps2 = Ps2Shown.NeedsNewerBay, OplCards = null }, gone: false);
        Off(CardTexts.WaitForPage, Input(Record()) with { Busy = CardTexts.WaitForPage }, gone: true);
        Off(CardTexts.NoSavesFolder, Input(Record()) with { SavesFolderProblem = "Access is denied." }, gone: true);

        // A name that can never go back says so before it asks to connect.
        var odd = Record(source: BayMemoryCards.SourceOf(Console, "SLUS_207.45;_0", "Bionicle"));
        Off(CardTexts.PutCardBackName, Input(odd), gone: true);
        Off(CardTexts.PutCardBackName, Input(odd) with { OplCards = null }, gone: false);

        // A change that didn't finish, whose record lists the card its folder doesn't have.
        Off("Connect again first: a change to this card didn't finish.", Input(Record(), new OplCardShown("SLUS_210.05_0", 0, null, Missing: true)), gone: true);

        static void Off(string why, CardPaneInput input, bool gone)
        {
            var view = CardPane.Of(input);
            Assert.Equal(Offered with { IsEnabled = false, Reason = why }, view.Links[0]);
            Assert.Equal(Offered with { IsEnabled = false, Reason = why }, view.Menu[0]);
            Assert.Equal(gone, CardPane.IsGone(input));
        }
    }

    // The question before such a backup is deleted: "The card stays as it is." only where there is a card, or that isn't known.
    [Fact]
    public void DeletingABackupSaysWhatItWasFor()
    {
        const string Deleted = "\"w.ps2\" is deleted from this PC for good. ";
        var asked = new DeleteWholeCardChoice(Record());

        Assert.Equal(Deleted + "The card stays as it is.", CardActions.QuestionFor(asked).Body);
        Assert.Equal(Deleted + "OPL's card for Kingdom Hearts II isn't on the PS2 any more, and this backup can put it back.", CardActions.QuestionFor(asked, gone: true).Body);
        Assert.Equal(
            Deleted + "OPL's card for Bionicle isn't on the PS2 any more.",
            CardActions.QuestionFor(new DeleteWholeCardChoice(Record(source: BayMemoryCards.SourceOf(Console, "SLUS_207.45;_0", "Bionicle"))), gone: true).Body);
        Assert.Equal(
            Deleted + "It is the only copy of what OPL's card for Kingdom Hearts II held before it was deleted.",
            CardActions.QuestionFor(new DeleteWholeCardChoice(Record(reason: WholeCardReason.BeforeDelete)), gone: true).Body);
    }

    // A backup whose Put it back was refused as it can't work isn't said to put the card back.
    [Fact]
    public void DeletingABackupWhosePutItBackWasRefusedOffersNone()
    {
        const string Deleted = "\"w.ps2\" is deleted from this PC for good. ";
        var record = Record();
        var asked = new DeleteWholeCardChoice(record);

        Assert.Equal(Deleted + "OPL's card for Kingdom Hearts II isn't on the PS2 any more, and this backup can put it back.", CardActions.QuestionFor(asked, Input(record)).Body);
        Assert.Equal(Deleted + "OPL's card for Kingdom Hearts II isn't on the PS2 any more.", CardActions.QuestionFor(asked, Input(record) with { PutBackRefused = true }).Body);
        Assert.Equal(Deleted + "The card stays as it is.", CardActions.QuestionFor(asked, Input(record, new OplCardShown("SLUS_210.05_0", 8 << 20, null))).Body);
    }

    // With several PS2s "memory card 1" is on each of them: also where the backup is the only copy.
    [Fact]
    public void DeletingABackupSaysWhosePs2ItsCardIsOf()
    {
        var several = new SeveralPs2s(key => key == Console ? "Bedroom" : "another PS2");
        var record = Record(source: CardSource.OfSlot(Console, 0), reason: WholeCardReason.BeforeFormat);
        var (one, two) = (CardActions.QuestionFor(new DeleteWholeCardChoice(record), Input(record)), CardActions.QuestionFor(new DeleteWholeCardChoice(record), Input(record) with { Several = several }));
        Assert.Equal("Delete this backup of memory card 1?", one.Title);
        Assert.EndsWith("It is the only copy of what memory card 1 held before it was formatted.", one.Body, StringComparison.Ordinal);
        Assert.Equal("Delete this backup of memory card 1 of Bedroom?", two.Title);
        Assert.EndsWith("It is the only copy of what memory card 1 of Bedroom held before it was formatted.", two.Body, StringComparison.Ordinal);
        Assert.Equal((two.Title, two.Body), (CardActions.QuestionFor(new DeleteWholeCardChoice(record), several: several).Title, CardActions.QuestionFor(new DeleteWholeCardChoice(record), several: several).Body));
    }

    // A refusal that can't work again takes the backup's offer with the news' link, until the PS2 may have changed, or for good.
    [Fact]
    public void ARefusalTakesTheOfferUntilThePs2MayHaveChanged()
    {
        var (one, changed) = (Record(), Record(file: @"C:\changed.ps2"));
        var offers = new PutBackOffers();
        var refused = new CardNews(CardNewsKind.Warn, "Kingdom Hearts II has a new card now", string.Empty);
        offers.Told(refused);
        Assert.False(offers.Refused(one));

        offers.Told(refused with { NoPutBack = new PutBackRefusal(@"c:\W.ps2", ForGood: false) });
        offers.Told(refused with { NoPutBack = new PutBackRefusal(changed.File, ForGood: true) });
        Assert.Equal((true, true), (offers.Refused(one), offers.Refused(changed)));

        // Another job's news says nothing of it; one that changed OPL's cards does, as a Connect or another page.
        offers.Told(refused);
        Assert.True(offers.Refused(one));
        offers.Told(refused with { OplCard = new OplCardNow("SLUS_210.05_1", null, []) });
        Assert.Equal((false, true), (offers.Refused(one), offers.Refused(changed)));
        offers.Told(refused with { NoPutBack = new PutBackRefusal(one.File, ForGood: false) });
        offers.Ps2Changed();
        Assert.Equal((false, true), (offers.Refused(one), offers.Refused(changed)));
    }

    private static WholeCardRecord Record(string file = @"C:\w.ps2", WholeCardReason reason = WholeCardReason.Asked, CardSource? source = null) =>
        new(file, "Kingdom Hearts II", new DateTimeOffset(new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local)), 3, reason, source ?? OplKh2, null);

    private static CardPaneInput Input(WholeCardRecord record, params OplCardShown[] cards) => new()
    {
        Kind = CardItemKind.WholeCard,
        Name = "Kingdom Hearts II, 27 Nov 2026",
        Ps2 = Ps2Shown.Read,
        WholeCard = record,
        OplCards = new OplCardsHere(Console, [new OplCardShown("SCUS_973.30_0", 8 << 20, null), .. cards]),
    };
}
