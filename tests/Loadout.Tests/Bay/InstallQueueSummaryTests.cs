using System.Globalization;
using Loadout.Drives;
using Loadout.Images;

namespace Loadout.Bay;

public sealed class InstallQueueSummaryTests : IDisposable
{
    // 731712 sectors of 2048 bytes is 1.40 GB, and 37486592 of 512 is 17.9 GB.
    private const uint GameSectors = 731712;
    private static readonly BayFreeSpace Roomy = new(TotalSectors: 83886080, FreeSectors: 37486592);
    private static readonly BayFreeSpace Tight = new(TotalSectors: 83886080, FreeSectors: 4000000);

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public InstallQueueSummaryTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [Fact]
    public void AGameShowsItsSizeOnThePs2AndNothingWhileUnknown()
    {
        Assert.Equal("1.40 GB", Game(QueueItemStatus.Ready).SizeLabel);
        Assert.Equal(1498546176, Game(QueueItemStatus.Ready).InstallBytes);
        Assert.Equal("–", (Game(QueueItemStatus.NeedsConversion) with { Layer0Sectors = 0 }).SizeLabel);
    }

    [Fact]
    public void ADualLayerGameCountsBothLayers()
    {
        var game = Game(QueueItemStatus.Ready) with { Layer1Sectors = GameSectors };

        Assert.Equal("2.79 GB", game.SizeLabel);
    }

    private const string Full = "OPL's partition is full. Delete cards no game uses on PS2 Setup's Memory cards tab, then choose Give memory cards… on Installed Games.";

    private static readonly InstallCardLeft NoRoom = new(InstallCardWhy.NoRoom, InstallCardHas.None, "No memory card: " + Full) { SizeMb = 8, Room = Full, OpensCards = true };

    private static BayQueueResult Result(InstallCardLeft? card = null, bool art = false, BayInstallOutcome outcome = BayInstallOutcome.Installed) =>
        new(Game(QueueItemStatus.Ready), outcome, "x") { CardLeftOut = card, ArtworkMissing = art };

    private static BayQueueResult Artless(string why) => Result(art: true) with { ArtworkWhy = why };

    private const string Play = "To play: press START on the PS2 to leave Loadout Bay, then open OPL. The game is in its hard disk list.";

    private const string PlayThem = "To play: press START on the PS2 to leave Loadout Bay, then open OPL. The games are in its hard disk list.";

    private static InstallSaid Said(params BayQueueResult[] results) => InstallQueueSummary.Installed(results, InstallTarget.Ps2("10.0.0.2"));

    // A game that got no memory card makes the result amber, in its headline, with the step that gives
    // the game its card and the button that opens the tab; missing artwork stays green.
    [Fact]
    public void AGameWithoutAMemoryCardMakesTheResultAmber()
    {
        Assert.Equal(new InstallSaid("Installed 1 game", "", false, false, Play), Said(Result()));
        Assert.Equal(new InstallSaid("Installed 2 games", "", false, false, PlayThem), Said(Result(), Result()));

        // A game for which there is no picture has that in its row's Detail alone: the news begins with how to play.
        Assert.Equal(new InstallSaid("Installed 1 game", "", false, false, Play), Said(Result(art: true)));
        Assert.Equal(new InstallSaid("Installed 3 games", "", false, false, PlayThem), Said(Result(art: true), Result(art: true), Result()));

        Assert.Equal(new InstallSaid("Installed 1 game, without a memory card", Full, true, true), Said(Result(NoRoom)));
        Assert.Equal(new InstallSaid("Installed 2 games, without memory cards", Full, true, true), Said(Result(NoRoom), Result(NoRoom)));
        Assert.Equal(new InstallSaid("Installed 5 games, 2 without a memory card", Full, true, true), Said(Result(NoRoom), Result(), Result(NoRoom), Result(), Result()));
        Assert.Equal(new InstallSaid("Installed 2 games, 1 without a memory card", Full, true, true), Said(Result(NoRoom), Result(art: true)));
        Assert.Equal(Full, Said(Result(NoRoom, art: true)).Detail);

        // Where the tab can delete nothing, it isn't named, nor opened.
        Assert.Equal(
            new InstallSaid("Installed 1 game, without a memory card", "OPL's partition is full.", true, false),
            Said(Result(NoRoom with { Row = "No memory card: OPL's partition is full.", Room = "OPL's partition is full.", OpensCards = false })));
    }

    // Artwork nobody could get, or that didn't fit, is something to do about: the reason, where the games share it, else the column that has them.
    [Fact]
    public void ArtworkThatCouldntBeHadSaysWhy()
    {
        const string Offline = "No artwork: is this PC on the internet?";
        const string Full = "Its artwork wasn't sent: OPL's partition is full.";
        Assert.Equal(new InstallSaid("Installed 1 game", Offline, false, false, Play), Said(Artless(Offline)));
        Assert.Equal(new InstallSaid("Installed 1 game", Full, false, false, Play), Said(Artless(Full)));
        Assert.Equal(Offline, Said(Artless(Offline), Artless(Offline), Result()).Detail);
        Assert.Equal("2 games got no artwork: the Detail column says why.", Said(Artless(Offline), Artless(Full), Result(art: true)).Detail);
        Assert.Equal("1 game got no artwork: the Detail column says why.", Said(Artless(Full), Result(art: true), Result()).Detail);
    }

    // Where it isn't known which partition OPL uses, the memory card and the artwork wait for the same: that is said once, and is a step before how to play.
    [Fact]
    public void WhatWaitsForOplsPartitionIsSaidOnce()
    {
        const string Why = "OPL's setting is lost. First choose the partition that has OPL's files.";
        var art = Artless("Its artwork wasn't sent: " + Why) with { ArtworkWaitsForOpl = true };
        var both = art with { CardLeftOut = new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.None, "Its memory card could not be made: " + Why) };
        Assert.Equal(new InstallSaid("Installed 1 game", "Its artwork wasn't sent: " + Why, false, false), Said(art));
        Assert.Equal(new InstallSaid("Installed 2 games", "Their artwork wasn't sent: " + Why, false, false), Said(art, art));
        Assert.Equal(new InstallSaid("Installed 1 game, without a memory card", "Its memory card could not be made: " + Why + " Nor was its artwork sent.", true, false), Said(both));
        Assert.Equal(new InstallSaid("Installed 2 games, without memory cards", "The Detail column says why. Their artwork wasn't sent: " + Why, true, false), Said(both, both));
        Assert.Equal("Its memory card could not be made: " + Why + " Nor was their artwork sent.", Said(both, art).Detail);
    }

    // How to play stands last, and is what the panel would cut: a long reason is the column's alone.
    [Fact]
    public void ALongReasonLeavesRoomForHowToPlay()
    {
        var stays = Artless("Its artwork wasn't copied: " + Loadout.Artwork.OwnPictureTexts.NotKeptFirst("the drive", "There's no room on C:."));
        Assert.Equal(new InstallSaid("Installed 1 game", "1 game got no artwork: the Detail column says why.", false, false, Play), Said(stays));
        Assert.Equal("2 games got no artwork: the Detail column says why.", Said(stays, stays).Detail);
    }

    // A game installed whole says how to play it, after what it lacks. One without its memory card has a step before that, for which Loadout
    // Bay still runs, so START isn't named there.
    [Fact]
    public void AfterAnInstallItSaysHowToPlay()
    {
        var ps2 = InstallTarget.Ps2("10.0.0.2");
        Assert.Equal(Play, ps2.Finished("", Said(Result()).Play));
        Assert.Equal("Why. " + Play, ps2.Finished(Said(Artless("Why.")).Detail, Said(Artless("Why.")).Play));
        var left = Said(Result(NoRoom, art: true));
        Assert.Equal("", left.Play);
        Assert.Equal(left.Detail, ps2.Finished(left.Detail, left.Play));
    }

    // Each reason in its own words: 8 MB that would fit, the old card that stays, one that couldn't be made; for different ones the
    // rows' Detail column.
    [Fact]
    public void TheResultSaysWhyByTheReasonTheGamesShare()
    {
        var smaller = new InstallCardLeft(InstallCardWhy.SmallerFits, InstallCardHas.None, "x") { SizeMb = 64, Room = "OPL's partition has no room for a 64 MB card, but an 8 MB one fits: choose Give memory cards… on Installed Games." };
        var old = new InstallCardLeft(InstallCardWhy.OldStays, InstallCardHas.Old, "OPL's partition has no room for a 64 MB card, so the old one stays, with its saves.") { SizeMb = 64, Room = "OPL's partition has no room for a 64 MB card, so the old one stays, with its saves." };
        var failed = new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.None, "Its memory card could not be made: x.");
        var kept = new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.Old, "It keeps its old memory card, as y.");
        const string Column = "The Detail column says why.";

        // The button goes with the words that name the tab.
        Assert.Equal(
            new InstallSaid("Installed 1 game, without a memory card", "OPL's partition has no room for a 64 MB card, but an 8 MB one fits: choose Give memory cards… on Installed Games.", true, false),
            Said(Result(smaller)));
        Assert.Equal(new InstallSaid("Installed 1 game, with its old memory card", old.Row, true, false), Said(Result(old)));
        Assert.Equal(
            new InstallSaid("Installed 2 games, with their old memory cards", "OPL's partition has no room for a 64 MB card, so the old ones stay, with their saves.", true, false),
            Said(Result(old), Result(old)));
        Assert.Equal("Installed 3 games, 1 with its old memory card", Said(Result(old), Result(), Result()).Headline);
        Assert.Equal("Installed 3 games, 2 with their old memory cards", Said(Result(old), Result(kept), Result()).Headline);

        Assert.Equal(new InstallSaid("Installed 1 game, without a memory card", failed.Row, true, false), Said(Result(failed)));
        Assert.Equal(new InstallSaid("Installed 1 game, with its old memory card", kept.Row, true, false), Said(Result(kept)));
        Assert.Equal(new InstallSaid("Installed 2 games, without memory cards", Column, true, false), Said(Result(failed), Result(failed)));
        Assert.Equal(new InstallSaid("Installed 2 games, without memory cards", Column, true, true), Said(Result(NoRoom), Result(failed)));

        // Some with their old card, some with none: none of them got a new one. The same where that isn't known.
        Assert.Equal(new InstallSaid("Installed 2 games, without new memory cards", Column, true, true), Said(Result(NoRoom), Result(old)));
        Assert.Equal("Installed 3 games, 2 without a new memory card", Said(Result(NoRoom), Result(old), Result()).Headline);
        Assert.Equal("Installed 1 game, without a new memory card", Said(Result(failed with { Has = InstallCardHas.NotKnown })).Headline);

        // The old card deleted and the new one not made: where its backup is, its row says, and the line of one game alone.
        const string Gone = "Its old card is deleted, and its backup is on that tab, under WHOLE-CARD BACKUPS: z.";
        var gone = NoRoom with { OldGone = Gone, Row = NoRoom.Row + " " + Gone };
        Assert.Equal(new InstallSaid("Installed 1 game, without a memory card", Full + " " + Gone, true, true), Said(Result(gone)));
        Assert.Equal(new InstallSaid("Installed 2 games, without memory cards", Column, true, true), Said(Result(gone), Result(NoRoom)));
    }

    [Fact]
    public void AnInstallSaysWhichGamesGotNoMemoryCardBesideOthersNotInstalled()
    {
        // The line names the others; the rows say why.
        Assert.Equal(("1 of those installed got no new memory card: the Detail column says why.", true), InstallQueueSummary.CardsLeftOut([Result(NoRoom), Result(outcome: BayInstallOutcome.Cancelled)]));
        Assert.Equal((null, false), InstallQueueSummary.CardsLeftOut([Result(), Result(outcome: BayInstallOutcome.Cancelled)]));
    }

    [Fact]
    public void AnEmptyQueueHasNoSummary()
    {
        Assert.Equal(string.Empty, InstallQueueSummary.Describe([], Roomy));
    }

    [Fact]
    public void WithNothingReadyThereIsNoTotal()
    {
        Assert.Equal("1 IN QUEUE · 0 READY", InstallQueueSummary.Describe([Game(QueueItemStatus.NeedsConversion)], Roomy));
    }

    [Fact]
    public void BeforeAConnectOnlyTheTotalShows()
    {
        Assert.Equal("2 IN QUEUE · 2 READY · 2.8 GB", InstallQueueSummary.Describe([Game(QueueItemStatus.Ready), Game(QueueItemStatus.Ready)], null));
    }

    [Fact]
    public void TheTotalOfTheReadyGamesIsSetAgainstTheFreeSpace()
    {
        var queue = new[] { Game(QueueItemStatus.Ready), Game(QueueItemStatus.Ready), Game(QueueItemStatus.Duplicate) };

        Assert.Equal("3 IN QUEUE · 2 READY · 2.8 GB OF 17.9 GB FREE", InstallQueueSummary.Describe(queue, Roomy));

        // With something typed in Find a game: how many it shows, and all that Install takes.
        Assert.Equal("1 OF 3 GAMES · 2 READY · 2.8 GB OF 17.9 GB FREE", InstallQueueSummary.Describe(queue, Roomy, 0, found: 1));
    }

    [Fact]
    public void AQueueThatDoesNotFitSaysSo()
    {
        var queue = new[] { Game(QueueItemStatus.Ready), Game(QueueItemStatus.Ready) };

        Assert.Equal("2 IN QUEUE · 2 READY · 2.8 GB, MORE THAN THE 1.9 GB FREE", InstallQueueSummary.Describe(queue, Tight));
    }

    [Fact]
    public void DuringABatchTheFreeSpaceGoesDownByWhatWasSent()
    {
        var queue = new[] { Game(QueueItemStatus.Installed), Game(QueueItemStatus.Ready) };

        Assert.Equal("2 IN QUEUE · 1 READY · 1.4 GB OF 16.5 GB FREE", InstallQueueSummary.Describe(queue, Roomy, (ulong)Game(QueueItemStatus.Ready).InstallBytes));
        Assert.Equal("2 IN QUEUE · 1 READY · 1.4 GB, MORE THAN THE 0.0 GB FREE", InstallQueueSummary.Describe(queue, Tight, 10UL << 30));
    }

    private static QueuePreviewItem Game(QueueItemStatus status) => new()
    {
        SourceFile = "game.iso",
        Layer0Sectors = GameSectors,
        Status = status,
    };
}
