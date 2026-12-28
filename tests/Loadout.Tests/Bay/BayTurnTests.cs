namespace Loadout.Bay;

public sealed class BayTurnTests
{
    [Fact]
    public async Task TwoTakesRunOneAfterTheOtherInTheOrderAsked()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var apps = turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        Assert.False(apps.IsCompleted);
        Assert.False(artwork.IsCompleted);
        Assert.Equal(BayUse.Install, turn.Holder);

        install.Dispose();
        Assert.True(apps.IsCompletedSuccessfully);
        Assert.False(artwork.IsCompleted);
        Assert.Equal(BayUse.Apps, turn.Holder);

        (await apps).Dispose();
        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Artwork, turn.Holder);

        (await artwork).Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AConnectionInItsTurnHoldsItUntilItCloses()
    {
        // A card job's every connection takes the turn right before it and gives it back as it closes (C17-5).
        using var fake = new FakeLoadoutBay();
        var turn = new BayTurn();
        var background = await turn.TakeInBackgroundAsync(BayUse.CardContents, CancellationToken.None);
        var connecting = turn.ConnectInTurnAsync(BayUse.CardJob, null, ct => LoadoutBayClient.ConnectAsync("127.0.0.1", fake.Port, ct), CancellationToken.None);

        // The background read gives way first.
        Assert.True(background.Wanted.IsCancellationRequested);
        Assert.False(connecting.IsCompleted);
        background.Dispose();
        var bay = await connecting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(BayUse.CardJob, turn.Holder);
        bay.Dispose();
        Assert.Null(turn.Holder);

        // A connection that fails gives the turn back too.
        await Assert.ThrowsAsync<LoadoutBayException>(() =>
            turn.ConnectInTurnAsync(BayUse.CardJob, null, _ => throw new LoadoutBayException("Loadout Bay couldn't be reached."), CancellationToken.None));
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task ACancelledWaitLeavesTheOrder()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var heard = new Heard();
        var apps = turn.TakeAsync(BayUse.Apps, heard, stop.Token);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var setup = turn.TakeAsync(BayUse.Setup, CancellationToken.None);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apps);
        Assert.Equal([BayUse.Install, null], heard.Said);
        Assert.Equal(BayUse.Install, turn.Holder);

        // The others keep their places: Artwork asked before PS2 Setup. The cancelled one hears no more.
        install.Dispose();
        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.False(setup.IsCompleted);
        Assert.Equal([BayUse.Install, null], heard.Said);
        (await artwork).Dispose();
        Assert.True(setup.IsCompletedSuccessfully);
        (await setup).Dispose();
        Assert.Null(turn.Holder);

        // Asked with a token already cancelled: nothing waits, nothing is taken.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.TakeAsync(BayUse.Apps, stop.Token));
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AWaitCancelledAsItsTurnComesIsPassedOver()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var apps = turn.TakeAsync(BayUse.Apps, stop.Token);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);

        // Cancelled, but its registration hasn't run yet: the release skips it. This reaches Release's pass-over only as
        // .NET runs a token's callbacks newest first, so ours (which lets Install go) before the turn's own; in the other
        // order it still passes, checking less (the wait ends cancelled and Artwork gets the turn either way).
        using (stop.Token.Register(() => install.Dispose()))
        {
            stop.Cancel();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apps);
        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Artwork, turn.Holder);
    }

    [Fact]
    public async Task ATakeWhileABackgroundTurnHoldsCancelsWantedAndGetsItWhenThatOneIsDisposed()
    {
        var turn = new BayTurn();
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        Assert.False(backup.Wanted.IsCancellationRequested);
        Assert.Equal(BayUse.AutoBackup, turn.Holder);

        var heard = new Heard();
        var installed = turn.TakeAsync(BayUse.InstalledGames, heard, CancellationToken.None);
        Assert.True(backup.Wanted.IsCancellationRequested);
        Assert.False(installed.IsCompleted);
        Assert.Equal(BayUse.AutoBackup, turn.Holder);
        Assert.Equal([BayUse.AutoBackup], heard.Said);

        backup.Dispose();
        Assert.True(installed.IsCompletedSuccessfully);
        Assert.Equal(BayUse.InstalledGames, turn.Holder);
        Assert.Equal([BayUse.AutoBackup, null], heard.Said);

        // Its holder may still look at why it stopped.
        Assert.True(backup.Wanted.IsCancellationRequested);
    }

    [Fact]
    public async Task ABackgroundTurnWaitsWhileAnythingHoldsOrWaitsAndIsServedAfterThem()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var backup = turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        var apps = turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        Assert.False(backup.IsCompleted);

        // Apps asked after the backup, and is served first.
        install.Dispose();
        Assert.True(apps.IsCompletedSuccessfully);
        Assert.False(backup.IsCompleted);

        (await apps).Dispose();
        Assert.True(backup.IsCompletedSuccessfully);
        Assert.Equal(BayUse.AutoBackup, turn.Holder);
        using var running = await backup;
        Assert.False(running.Wanted.IsCancellationRequested);
    }

    [Fact]
    public async Task TheMemoryCardsTabsContentsReadGivesWayToTheAutomaticBackupAndGoesOnAfterIt()
    {
        var turn = new BayTurn();
        var contents = await turn.TakeInBackgroundAsync(BayUse.CardContents, CancellationToken.None);

        // The automatic backup's ask makes the contents read give way, and it is served when that one lets go.
        var backup = turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        Assert.True(contents.Wanted.IsCancellationRequested);
        Assert.False(backup.IsCompleted);
        var again = turn.TakeInBackgroundAsync(BayUse.CardContents, CancellationToken.None);
        contents.Dispose();
        Assert.True(backup.IsCompletedSuccessfully);
        Assert.Equal(BayUse.AutoBackup, turn.Holder);

        // The contents read asking again doesn't make the backup give way; it goes on after it.
        using (var running = await backup)
        {
            Assert.False(running.Wanted.IsCancellationRequested);
            Assert.False(again.IsCompleted);
        }

        Assert.True(again.IsCompletedSuccessfully);
        using var after = await again;
        Assert.Equal(BayUse.CardContents, turn.Holder);
        Assert.False(after.Wanted.IsCancellationRequested);
    }

    [Fact]
    public async Task TheAutomaticBackupIsServedBeforeAContentsReadThatAskedFirst()
    {
        var turn = new BayTurn();
        var read = await turn.TakeAsync(BayUse.Setup, CancellationToken.None);
        var contents = turn.TakeInBackgroundAsync(BayUse.CardContents, CancellationToken.None);
        var backup = turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);

        read.Dispose();

        Assert.True(backup.IsCompletedSuccessfully);
        Assert.False(contents.IsCompleted);
        (await backup).Dispose();
        Assert.True(contents.IsCompletedSuccessfully);
        (await contents).Dispose();
        Assert.Null(turn.Holder);
    }

    // After a Connect three ask at once. The last change of OPL's partition is looked at after the Files tab's changes, and before the backup of
    // the saves, which is to read OPL's partition once that change is cleared up.
    [Fact]
    public async Task TheLooksOfAConnectAreServedInTheirOrderWhoeverAsksFirst()
    {
        var turn = new BayTurn();
        var read = await turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var asked = new[] { BayUse.CardContents, BayUse.AutoBackup, BayUse.OplLook, BayUse.FilesLook }.Select(use => turn.TakeInBackgroundAsync(use, CancellationToken.None)).ToList();
        read.Dispose();

        foreach (var (at, use) in new[] { (3, BayUse.FilesLook), (2, BayUse.OplLook), (1, BayUse.AutoBackup), (0, BayUse.CardContents) })
        {
            Assert.True(asked[at].IsCompletedSuccessfully, use + " isn't served.");
            Assert.Equal(use, turn.Holder);
            (await asked[at]).Dispose();
        }

        Assert.Equal("Loadout is looking at the last change of OPL's partition.", BayTurn.UsingIt(BayUse.OplLook));
    }

    [Fact]
    public async Task ABackgroundTurnIsTakenAtOnceWhenNothingHoldsAndItsWaitCanBeCancelled()
    {
        var turn = new BayTurn();
        var first = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var second = turn.TakeInBackgroundAsync(BayUse.AutoBackup, stop.Token);

        // Another background asker doesn't make the one holding give way.
        Assert.False(first.Wanted.IsCancellationRequested);
        Assert.False(second.IsCompleted);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        first.Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task HolderAndChangedFollowEachTakeAndRelease()
    {
        var turn = new BayTurn();
        var seen = new List<BayUse?>();
        turn.Changed += (sender, _) => seen.Add(((BayTurn)sender!).Holder);
        Assert.Null(turn.Holder);

        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var setup = turn.TakeAsync(BayUse.Setup, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var apps = turn.TakeAsync(BayUse.Apps, stop.Token);

        // Asking and a cancelled wait change nothing.
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apps);
        Assert.Equal([BayUse.Install], seen);

        install.Dispose();
        (await setup).Dispose();
        Assert.Equal([BayUse.Install, BayUse.Setup, null], seen);
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AWaitHearsWhoHoldsTheTurnUntilItEnds()
    {
        var turn = new BayTurn();
        var atOnce = new Heard();
        var install = await turn.TakeAsync(BayUse.Install, atOnce, CancellationToken.None);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var heard = new Heard();
        var installed = turn.TakeAsync(BayUse.InstalledGames, heard, CancellationToken.None);

        install.Dispose();
        (await artwork).Dispose();
        (await installed).Dispose();

        // Taken at once, a turn hears nothing; one that waits hears each holder, then null when its own comes.
        Assert.Empty(atOnce.Said);
        Assert.Equal([BayUse.Install, BayUse.Artwork, null], heard.Said);
    }

    [Fact]
    public async Task AWaitHearsItsEndLastEvenWhenTheHolderLetsGoAsItHearsOfIt()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var heard = new Heard(holder =>
        {
            if (holder == BayUse.Install)
            {
                install.Dispose();
            }
        });

        var apps = turn.TakeAsync(BayUse.Apps, heard, CancellationToken.None);

        Assert.True(apps.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Apps, turn.Holder);
        Assert.Equal([BayUse.Install, null], heard.Said);
    }

    [Fact]
    public async Task AWaitThatEndsBeforeItHearsWhoHoldsTheTurnHearsNothing()
    {
        // The automatic backup gives way at once, as the page asks: the page's turn comes before it is told what held it.
        var turn = new BayTurn();
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        using var givingWay = backup.Wanted.Register(backup.Dispose);
        var heard = new Heard();

        var apps = turn.TakeAsync(BayUse.Apps, heard, CancellationToken.None);

        Assert.True(apps.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Apps, turn.Holder);
        Assert.Empty(heard.Said);
    }

    [Fact]
    public async Task AReportThatThrowsNeverKeepsTheTurnFromTheNextOne()
    {
        // A waiting page whose progress fails as it hears of a change: the turn goes on as if it hadn't.
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var reports = 0;
        var failing = new Heard(_ =>
        {
            if (++reports > 1)
            {
                throw new InvalidOperationException("A page's progress failed.");
            }
        });
        var apps = turn.TakeAsync(BayUse.Apps, failing, CancellationToken.None);

        // Apps hears that Artwork holds it now, and fails: Artwork has its turn all the same.
        Assert.Throws<InvalidOperationException>(install.Dispose);
        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Artwork, turn.Holder);

        // Apps hears that its wait ended, and fails: it has its turn all the same, and gives it back.
        Assert.Throws<InvalidOperationException>((await artwork).Dispose);
        Assert.True(apps.IsCompletedSuccessfully);
        Assert.Equal(BayUse.Apps, turn.Holder);
        (await apps).Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AReportThatThrowsNeverKeepsTheNextHolderFromHearingItsWaitEnded()
    {
        // Apps' progress fails as it hears that Artwork holds the turn: Artwork, served, still hears its wait end.
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var artworkHeard = new Heard();
        var artwork = turn.TakeAsync(BayUse.Artwork, artworkHeard, CancellationToken.None);
        var reports = 0;
        var failing = new Heard(_ =>
        {
            if (++reports > 1)
            {
                throw new InvalidOperationException("A page's progress failed.");
            }
        });
        var apps = turn.TakeAsync(BayUse.Apps, failing, CancellationToken.None);

        Assert.Throws<InvalidOperationException>(install.Dispose);
        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.Equal([BayUse.Install, null], artworkHeard.Said);

        // Apps still waits, and is served next.
        Assert.False(apps.IsCompleted);
        Assert.Throws<InvalidOperationException>((await artwork).Dispose);
        Assert.True(apps.IsCompletedSuccessfully);
        (await apps).Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AWantedCallbackThatThrowsLeavesItsAskerOutOfTheQueue()
    {
        // A background holder's callback on Wanted fails as a page asks: the page gets the failure, never the turn, so
        // the turn is free again once the background holder lets go.
        var turn = new BayTurn();
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        using var failing = backup.Wanted.Register(() => throw new InvalidOperationException("A holder's callback failed."));

        Assert.Throws<AggregateException>(() => { _ = turn.TakeAsync(BayUse.Apps, new Heard(), CancellationToken.None); });
        Assert.True(backup.Wanted.IsCancellationRequested);

        backup.Dispose();
        Assert.Null(turn.Holder);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        Assert.True(artwork.IsCompletedSuccessfully);
        (await artwork).Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task WantedIsCancelledOnTheAskersThreadBeforeItsTakeReturns()
    {
        // C14-10: so a background holder polls Wanted between two requests, or registers only callbacks that neither block
        // nor throw (the asker is a page, on the UI thread).
        var turn = new BayTurn();
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        int? cancelledOn = null;
        using var seen = backup.Wanted.Register(() => cancelledOn = Environment.CurrentManagedThreadId);

        var apps = turn.TakeAsync(BayUse.Apps, CancellationToken.None);

        Assert.Equal(Environment.CurrentManagedThreadId, cancelledOn);
        Assert.False(apps.IsCompleted);
        backup.Dispose();
        (await apps).Dispose();
    }

    [Fact]
    public async Task TakeOrNullGivesTheTurnOrNullWhenItsWaitIsStopped()
    {
        var turn = new BayTurn();

        // Free: the turn at once, which hears nothing.
        var heardFree = new Heard();
        using (var free = await turn.TakeOrNullAsync(BayUse.Setup, heardFree, CancellationToken.None))
        {
            Assert.NotNull(free);
            Assert.Equal(BayUse.Setup, turn.Holder);
        }

        Assert.Null(turn.Holder);
        Assert.Empty(heardFree.Said);

        // Stopped while it waits: null, and nothing held.
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var heard = new Heard();
        var setup = turn.TakeOrNullAsync(BayUse.Setup, heard, stop.Token);
        Assert.False(setup.IsCompleted);
        stop.Cancel();
        Assert.Null(await setup);
        Assert.Equal([BayUse.Install, null], heard.Said);

        // Stopped before it asks: null, nothing queued.
        Assert.Null(await turn.TakeOrNullAsync(BayUse.Setup, null, stop.Token));
        install.Dispose();
        Assert.Null(turn.Holder);

        // Its turn come after a wait: held until disposed.
        var apps = await turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var waited = turn.TakeOrNullAsync(BayUse.Setup, null, CancellationToken.None);
        apps.Dispose();
        using (var held = await waited)
        {
            Assert.NotNull(held);
            Assert.Equal(BayUse.Setup, turn.Holder);
        }

        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AnAskerWhoseFirstReportThrowsIsNeverServed()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var failing = new Heard(_ => throw new InvalidOperationException("A page's progress failed."));
        Assert.Throws<InvalidOperationException>(() => { _ = turn.TakeAsync(BayUse.Apps, failing, CancellationToken.None); });

        // Its asker never got a task to wait on, so it never holds the turn: Artwork, asked after it, is next.
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        install.Dispose();
        Assert.True(artwork.IsCompletedSuccessfully);
        (await artwork).Dispose();
        Assert.Null(turn.Holder);
    }

    [Fact]
    public void AChangedHandlerThatThrowsAsTheTurnIsTakenLeavesItFree()
    {
        var turn = new BayTurn();
        var fail = true;
        turn.Changed += (_, _) =>
        {
            if (fail)
            {
                fail = false;
                throw new InvalidOperationException("A subscriber failed.");
            }
        };

        Assert.Throws<InvalidOperationException>(() => { _ = turn.TakeAsync(BayUse.Install, CancellationToken.None); });
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task AWaitNeverHearsAnOlderHolderAfterANewerOneToldFromAnotherThread()
    {
        // Between Apps joining the queue and its first report, another thread lets Install go: Artwork takes the turn,
        // and Apps hears so from that thread. Apps' own first report, of Install, is older, so Apps never hears it.
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        turn.Queued = () =>
        {
            var other = new Thread(install.Dispose);
            other.Start();
            other.Join();
        };
        var heard = new Heard();

        var apps = turn.TakeAsync(BayUse.Apps, heard, CancellationToken.None);
        turn.Queued = null;

        Assert.True(artwork.IsCompletedSuccessfully);
        Assert.False(apps.IsCompleted);
        Assert.Equal([BayUse.Artwork], heard.Said);
    }

    [Fact]
    public async Task DisposingTwiceIsOneRelease()
    {
        var turn = new BayTurn();
        var install = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var apps = turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var backup = turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);

        install.Dispose();
        install.Dispose();
        Assert.Equal(BayUse.Apps, turn.Holder);
        Assert.False(backup.IsCompleted);

        (await apps).Dispose();
        var running = await backup;
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var setup = turn.TakeAsync(BayUse.Setup, CancellationToken.None);
        running.Dispose();
        running.Dispose();
        Assert.Equal(BayUse.Artwork, turn.Holder);
        Assert.False(setup.IsCompleted);
    }

    [Fact]
    public async Task AHoldReleasedBeforeItsQuestionLetsOthersUseLoadoutBayWhileTheQuestionIsOpen()
    {
        // A page reads, lets go of the turn, then asks: while the question is open, another page connects and the
        // automatic backup goes on; the answer takes the turn again, in its place among those who asked.
        var turn = new BayTurn();
        var question = new TaskCompletionSource<bool>();
        async Task<bool> PageAsync()
        {
            using (await turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None))
            {
                // The read.
            }

            if (!await question.Task)
            {
                return false;
            }

            using (await turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None))
            {
                return true;
            }
        }

        var page = PageAsync();
        Assert.Null(turn.Holder);
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        var artwork = turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        Assert.True(backup.Wanted.IsCancellationRequested);
        backup.Dispose();
        var sending = await artwork;

        question.SetResult(true);
        await Task.Yield();
        Assert.False(page.IsCompleted);
        sending.Dispose();
        Assert.True(await page.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null(turn.Holder);
    }

    [Fact]
    public void TheWaitSaysWhoUsesLoadoutBay()
    {
        Assert.Equal("Waiting for Loadout Bay", BayTurn.Waiting);
        Assert.Equal("An install is using it.", BayTurn.UsingIt(BayUse.Install));
        Assert.Equal("Installed Games is using it.", BayTurn.UsingIt(BayUse.InstalledGames));
        Assert.Equal("The Apps page is using it.", BayTurn.UsingIt(BayUse.Apps));
        Assert.Equal("Artwork is using it.", BayTurn.UsingIt(BayUse.Artwork));
        Assert.Equal("PS2 Setup is using it.", BayTurn.UsingIt(BayUse.Setup));
        Assert.Equal("The Memory cards tab is using it.", BayTurn.UsingIt(BayUse.CardJob));
        Assert.Equal("The Memory cards tab is using it.", BayTurn.UsingIt(BayUse.CardContents));
        Assert.Equal("Loadout is checking a card after a change that didn't finish.", BayTurn.UsingIt(BayUse.PutRight));
        Assert.Equal("The automatic backup of the PS2's saves is using it, and stops after the save it is copying.", BayTurn.UsingIt(BayUse.AutoBackup));
        foreach (var (use, says) in new[] { (BayUse.OplMove, "Loadout is changing OPL's partition."), (BayUse.OplRemoval, "Loadout is removing OPL's old partition.") })
        {
            Assert.All([BayTurn.UsingIt(use), BayTurn.UsingIt(use, waiting: BayUse.FilesJob), BayTurn.UsingIt(use, waiting: BayUse.Setup)], line => Assert.Equal(says, line));
        }

        Assert.Equal("Waiting for Loadout Bay. Installed Games is using it.", BayTurn.WaitingLine(BayUse.InstalledGames));
        Assert.Equal("Cancelled while waiting for Loadout Bay.", BayTurn.Cancelled);

        // A page waiting behind its own page's job says so: PS2 Setup's tabs and its card jobs are
        // one page. A put-right is no job, and says what holds Loadout Bay.
        Assert.Equal("The job before it is using it.", BayTurn.UsingIt(BayUse.CardJob, waiting: BayUse.Setup));
        Assert.Equal("Loadout is checking a card after a change that didn't finish.", BayTurn.UsingIt(BayUse.PutRight, waiting: BayUse.CardJob));
        Assert.Equal("Loadout is checking a card after a change that didn't finish.", BayTurn.UsingIt(BayUse.PutRight, waiting: BayUse.Setup));
        Assert.Equal("The job before it is using it.", BayTurn.UsingIt(BayUse.InstalledGames, waiting: BayUse.InstalledGames));
        Assert.Equal("An install is using it.", BayTurn.UsingIt(BayUse.Install, waiting: BayUse.Setup));
        Assert.Equal("The Memory cards tab is using it.", BayTurn.UsingIt(BayUse.CardJob, waiting: BayUse.Apps));

        // Behind the tab's own read of the PS2's cards, a job of the tab is told that read, not a job the user never began.
        Assert.Equal("Loadout is still reading the PS2's cards.", BayTurn.UsingIt(BayUse.CardContents, waiting: BayUse.CardJob));
        Assert.Equal("Loadout is still reading the PS2's cards.", BayTurn.UsingIt(BayUse.CardContents, waiting: BayUse.Setup));
        Assert.Equal("The Memory cards tab is using it.", BayTurn.UsingIt(BayUse.CardContents, waiting: BayUse.Install));
    }

    [Fact]
    public async Task TheFirstPageInLineIsKnownWhileABackgroundTurnGivesWay()
    {
        var turn = new BayTurn();
        Assert.Null(turn.Asking);
        var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        Assert.Null(turn.Asking);

        var installed = turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);
        var apps = turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        Assert.True(backup.Wanted.IsCancellationRequested);
        Assert.Equal(BayUse.InstalledGames, turn.Asking);

        backup.Dispose();
        (await installed).Dispose();
        (await apps).Dispose();
        Assert.Null(turn.Asking);
    }

    // Hears each report as it is made, on the thread that makes it, and may act on it there.
    private sealed class Heard(Action<BayUse?>? then = null) : IProgress<BayUse?>
    {
        public List<BayUse?> Said { get; } = [];

        public void Report(BayUse? value)
        {
            Said.Add(value);
            then?.Invoke(value);
        }
    }
}
