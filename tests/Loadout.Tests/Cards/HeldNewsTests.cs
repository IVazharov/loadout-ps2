namespace Loadout.Cards;

/// <summary>
/// News that isn't the running job's never takes the place of the job's line (fix round 9b): it waits for the job's end. It
/// never joins the job's news as its second line either (Tester J's J5, fix round 10b): once the job's news has had its moment,
/// the held one follows on its own, with its own kind, or only stays in Logs when newer news came meanwhile.
/// </summary>
public sealed class HeldNewsTests
{
    private static readonly CardNews Gone = CardTexts.NotThereAnyMore(@"C:\PCSX2\memcards\Mcd001.ps2");

    private static readonly CardNews Copied = new(CardNewsKind.Ok, "2 saves copied to memory card 1", "They're on PCSX2's Mcd002 as well.")
    {
        Link = new CardNewsLink(CardNewsLinkKind.ShowCard, "Show memory card 1"),
    };

    // Whatever object stands for the news shown, as the page's status does.
    private readonly object _copiedShown = new();

    private readonly HeldNews _held = new();

    [Fact]
    public void WhileNothingRunsNewsShowsAtOnce()
    {
        Assert.Same(Gone, _held.Tell(Gone, runs: false));
        Assert.False(_held.Any);
        Assert.Null(_held.Next(null));
    }

    [Fact]
    public void WhileAJobRunsItIsHeldAndFollowsTheJobsOwnNewsOnItsOwn()
    {
        // "Leave the card in the PS2 ..." stays.
        Assert.Null(_held.Tell(Gone, runs: true));
        Assert.True(_held.Any);

        // The job's news shows as it is; what was held follows it, once that had its moment, as news of its own kind.
        _held.Follow(_copiedShown);
        Assert.True(_held.Any);
        var next = _held.Next(_copiedShown);
        Assert.Same(Gone, next);
        Assert.Equal(CardNewsKind.Warn, next!.Kind);

        // Once.
        Assert.False(_held.Any);
        Assert.Null(_held.Next(_copiedShown));
        Assert.True(HeldNews.Moment >= TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void NewerNewsThanTheJobsLeavesItInLogsOnly()
    {
        // A failure, a drive's card put right, another job's news: told after the job's, it isn't covered by older news.
        Assert.Null(_held.Tell(Gone, runs: true));
        _held.Follow(_copiedShown);
        Assert.Null(_held.Next(new object()));
        Assert.False(_held.Any);
        Assert.Null(_held.Next(_copiedShown));

        // The same words told again are newer news too.
        Assert.Null(_held.Tell(Gone, runs: true));
        _held.Follow(Copied);
        Assert.Null(_held.Next(Copied with { }));
        Assert.False(_held.Any);
    }

    [Fact]
    public void WhereNothingHasNewsOfItsOwnWhatWasHeldShowsAsItIs()
    {
        Assert.Null(_held.Tell(Gone, runs: true));
        Assert.True(_held.Any);
        Assert.Same(Gone, _held.Next(null));
        Assert.False(_held.Any);
        Assert.Null(_held.Next(null));
    }

    [Fact]
    public void ItComesAfterOnlyNewsToldSinceItWasHeld()
    {
        // The tab's news from before another tab's save began is minutes old by its end: what was held meanwhile isn't about it.
        var older = new CardNews(CardNewsKind.Ok, "2 saves copied to memory card 1", string.Empty);
        Assert.Null(_held.Tell(Gone, runs: true, there: older));
        Assert.False(_held.ComesAfter(older));
        Assert.False(_held.ComesAfter(null));

        // News told meanwhile, the same words among it, such as the same copy made again: after it, also once more was held.
        var since = older with { };
        Assert.True(_held.ComesAfter(since));
        Assert.Null(_held.Tell(CardTexts.NotThereAnyMore(@"D:\Mcd002.ps2"), runs: true, there: since));
        Assert.True(_held.ComesAfter(since));
        Assert.False(_held.ComesAfter(older));

        // The next time goes by the news there then.
        Assert.NotNull(_held.Next(null));
        Assert.NotNull(_held.Next(null));
        Assert.Null(_held.Tell(Gone, runs: true, there: since));
        Assert.False(_held.ComesAfter(since));
        Assert.True(_held.ComesAfter(older));

        // With none there as it was held, any is newer.
        _held.Next(null);
        Assert.Null(_held.Tell(Gone, runs: true, there: null));
        Assert.True(_held.ComesAfter(older));
        Assert.Same(Gone, _held.Tell(Gone, runs: false, there: older));
    }

    [Fact]
    public void SeveralFollowOneAnotherEachOnceInTheirOrderEachWithItsKind()
    {
        var other = CardTexts.NotThereAnyMore(@"D:\Mcd002.ps2");
        var leftOut = CardTexts.LeftOutOfDrag([("FINAL FANTASY X", true)]);
        foreach (var news in new[] { Gone, other, Gone, leftOut })
        {
            Assert.Null(_held.Tell(news, runs: true));
        }

        _held.Follow(_copiedShown);
        Assert.Same(Gone, _held.Next(_copiedShown));

        // Each follows the one shown before it, never joined to it.
        _held.Follow(Gone);
        Assert.Same(other, _held.Next(Gone));
        _held.Follow(other);
        var last = _held.Next(other);
        Assert.Same(leftOut, last);
        Assert.Equal(leftOut.Kind, last!.Kind);
        Assert.False(_held.Any);
    }
}
