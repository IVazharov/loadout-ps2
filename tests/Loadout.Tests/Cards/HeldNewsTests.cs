namespace Loadout.Cards;

/// <summary>News that isn't the running job's never takes the place of the job's line (fix round 9b): it waits for the job's end.</summary>
public sealed class HeldNewsTests
{
    private static readonly CardNews Gone = CardTexts.NotThereAnyMore(@"C:\PCSX2\memcards\Mcd001.ps2");

    private static readonly CardNews Copied = new(CardNewsKind.Ok, "2 saves copied to memory card 1", "They're on PCSX2's Mcd002 as well.")
    {
        Link = new CardNewsLink(CardNewsLinkKind.ShowCard, "Show memory card 1"),
    };

    private readonly HeldNews _held = new();

    [Fact]
    public void WhileNothingRunsNewsShowsAtOnce()
    {
        Assert.Same(Gone, _held.Tell(Gone, runs: false));
        Assert.Null(_held.Rest());
        Assert.Same(Copied, _held.Ended(Copied));
    }

    [Fact]
    public void WhileAJobRunsItIsHeldAndComesAfterTheJobsOwnNews()
    {
        // "Leave the card in the PS2 ..." stays.
        Assert.Null(_held.Tell(Gone, runs: true));

        // The job's outcome and its link stay first.
        var shown = _held.Ended(Copied);
        Assert.Equal((CardNewsKind.Ok, "2 saves copied to memory card 1", "They're on PCSX2's Mcd002 as well. Mcd001.ps2 isn't there any more."), (shown.Kind, shown.Headline, shown.Detail));
        Assert.Same(Copied.Link, shown.Link);

        // Once.
        Assert.Same(Copied, _held.Ended(Copied));
        Assert.Null(_held.Rest());
    }

    [Fact]
    public void AFailureToldMeanwhileStaysFirst()
    {
        // The job failed: how it ended stays the headline, with its kind.
        var failed = new CardNews(CardNewsKind.Error, "Nothing was copied", "The PS2 didn't answer");
        Assert.Null(_held.Tell(Gone, runs: true));
        var shown = _held.Ended(failed);
        Assert.Equal((CardNewsKind.Error, "Nothing was copied", "The PS2 didn't answer. Mcd001.ps2 isn't there any more."), (shown.Kind, shown.Headline, shown.Detail));

        // News of the tab's that came by itself meanwhile, a drive's card put right among them, keeps its place the same way.
        Assert.Equal("Plug the drive in again. Mcd001.ps2 isn't there any more.", CardTexts.AfterNews("Plug the drive in again.", Gone));
        Assert.Equal("Mcd001.ps2 isn't there any more.", CardTexts.AfterNews(string.Empty, Gone));

        // Asked for again before that news was read: said once.
        Assert.Equal("Plug the drive in again. Mcd001.ps2 isn't there any more.", CardTexts.AfterNews("Plug the drive in again. Mcd001.ps2 isn't there any more.", Gone));
    }

    [Fact]
    public void WhereNothingHasNewsOfItsOwnWhatWasHeldShowsAsItIs()
    {
        Assert.Null(_held.Tell(Gone, runs: true));
        Assert.True(_held.Any);
        Assert.Same(Gone, _held.Rest());
        Assert.False(_held.Any);
        Assert.Null(_held.Rest());
    }

    [Fact]
    public void ItJoinsOnlyNewsToldSinceItWasHeld()
    {
        // The tab's news from before another tab's save began is minutes old by its end: what was held meanwhile isn't about it.
        var older = new CardNews(CardNewsKind.Ok, "2 saves copied to memory card 1", string.Empty);
        Assert.Null(_held.Tell(Gone, runs: true, there: older));
        Assert.False(_held.JoinsAfter(older));
        Assert.False(_held.JoinsAfter(null));

        // News told meanwhile, the same words among it, such as the same copy made again: after it, also once more was held.
        var since = older with { };
        Assert.True(_held.JoinsAfter(since));
        Assert.Null(_held.Tell(CardTexts.NotThereAnyMore(@"D:\Mcd002.ps2"), runs: true, there: since));
        Assert.True(_held.JoinsAfter(since));
        Assert.False(_held.JoinsAfter(older));

        // The next time goes by the news there then.
        Assert.NotNull(_held.Rest());
        Assert.Null(_held.Tell(Gone, runs: true, there: since));
        Assert.False(_held.JoinsAfter(since));
        Assert.True(_held.JoinsAfter(older));

        // With none there as it was held, any is newer.
        _held.Rest();
        Assert.Null(_held.Tell(Gone, runs: true, there: null));
        Assert.True(_held.JoinsAfter(older));
        Assert.Same(Gone, _held.Tell(Gone, runs: false, there: older));
    }

    [Fact]
    public void SeveralAreEachSaidOnceInTheirOrder()
    {
        var other = CardTexts.NotThereAnyMore(@"D:\Mcd002.ps2");
        var leftOut = CardTexts.LeftOutOfDrag([("FINAL FANTASY X", true)]);
        foreach (var news in new[] { Gone, other, Gone, leftOut })
        {
            Assert.Null(_held.Tell(news, runs: true));
        }

        var shown = _held.Rest()!;
        Assert.Equal(
            (CardNewsKind.Warn, "Mcd001.ps2 isn't there any more", "Mcd002.ps2 isn't there any more. 1 save was left out. FINAL FANTASY X may be incomplete. Export\u2026 saves it."),
            (shown.Kind, shown.Headline, shown.Detail));

        // After news without a detail, as an export's.
        _held.Tell(Gone, runs: true);
        Assert.Equal("Mcd001.ps2 isn't there any more.", _held.Ended(new CardNews(CardNewsKind.Ok, "3 saves exported to My saves", string.Empty)).Detail);
    }
}
