using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Setup;

namespace Loadout.Bay;

/// <summary>
/// A Loadout Bay that takes the connection and doesn't answer the greeting: it serves another PC, ends what it was at when a PC went, or hangs. From
/// here that is all the same, so every page says to look at the TV first, and to switch the PS2 off only where no other PC uses it (a copy from one shows
/// no figures on the TV, however long it takes) and nothing went on there for longer than any single request takes.
/// </summary>
public sealed class SilentBayTests
{
    internal const string Says =
        "Loadout Bay is on but doesn't answer. It may be busy, also for another PC. Look at the TV: once it's done, press Connect. "
        + "Switch the PS2 off and on only if no other PC uses it and the TV still says the same after 15 minutes.";

    private static LoadoutBayException Silent => new(BaySearch.OnButSilent) { TimedOut = true, NoAnswer = true, OnButSilent = true };

    [Fact]
    public async Task AConnectionTakenAndNotAnsweredSaysToLookAtTheTv()
    {
        using var held = new ManualResetEventSlim();
        using var bay = new FakeLoadoutBay();
        bay.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
        LoadoutBayClient.GreetingWait.Value = TimeSpan.FromMilliseconds(300);

        foreach (var connects in new Func<Task<LoadoutBayClient>>[]
        {
            () => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port), () => LoadoutBayClient.ConnectForUpgradeAsync("127.0.0.1", bay.Port), () => bay.Listed.ConnectAsync("127.0.0.1", bay.Port),
        })
        {
            var error = await Assert.ThrowsAsync<LoadoutBayException>(connects);

            Assert.Equal(Says, error.Message);
            Assert.Equal((true, true, true, false), (error.OnButSilent, error.TimedOut, error.NoAnswer, error.Unreachable));

            // The Logs page has the address, and how long that was.
            Assert.Contains("127.0.0.1, port " + bay.Port, error.LogText, StringComparison.Ordinal);
        }

        // One each, which waited there until Loadout Bay went on.
        held.Set();
        LoadoutBayClient.GreetingWait.Value = null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal(4, bay.ConnectionsTaken);
    }

    // While Loadout Bay works, the PS2's network keeps the connections that wait for it, those of a Connect that gave up too: the next one is taken and reset
    // at once. To a person that is the same Loadout Bay that doesn't answer, never a connection that was lost, and it is said then, not after another try:
    // new connections, one each second, ended the install of another PC.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConnectionEndedBeforeItsGreetingsAnswerIsTheOnlyOneAndSaysTheSame(bool reset)
    {
        using var bay = new FakeLoadoutBay { ConnectionsReset = reset ? int.MaxValue : 0 };
        bay.BeforeCommand = reset ? null : _ => throw new IOException("The connection's end, before the answer.");

        var made = 0;
        foreach (var connects in new Func<Task<LoadoutBayClient>>[]
        {
            () => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port), () => LoadoutBayClient.ConnectForUpgradeAsync("127.0.0.1", bay.Port), () => bay.Listed.ConnectAsync("127.0.0.1", bay.Port),
        })
        {
            var pressed = System.Diagnostics.Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<LoadoutBayException>(connects);

            Assert.Equal(++made, bay.ConnectionsTaken);
            Assert.Equal((Says, true, true, true, false), (error.Message, error.OnButSilent, error.TimedOut, error.NoAnswer, error.Unreachable));
            Assert.Equal(Says + " (127.0.0.1, port " + bay.Port + ": the PS2 ended the connection before Loadout Bay answered)", error.LogText);

            // "Reading…" is on screen long enough to be seen: with the same words over the same words, a press would look as if it did nothing.
            Assert.InRange(pressed.Elapsed.TotalSeconds, 0.45, 10);
        }

        // Cancel ends that moment too.
        using (var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port, stop.Token));
        }

        // The next press, once it is free, reads the PS2.
        (bay.ConnectionsReset, bay.BeforeCommand) = (0, null);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal(made + 2, bay.ConnectionsTaken);
    }

    // A wait that asks again by itself makes one connection after the other, at its own pace, also where each is ended at once, and says nothing of the TV.
    [Fact]
    public async Task TheWaitForANewLoadoutBayKeepsItsPace()
    {
        using var bay = new FakeLoadoutBay { ConnectionsReset = int.MaxValue };
        var waits = System.Diagnostics.Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.WaitForAsync("127.0.0.1", BayUpgrade.NewTag(), TimeSpan.FromSeconds(1), bay.Port));

        Assert.InRange(bay.ConnectionsTaken, 1, (int)(waits.Elapsed / BayUpgrade.RetryInterval) + 1);
        Assert.StartsWith("The new Loadout Bay did not answer within 1 seconds: The connection to Loadout Bay was lost. ", error.Message, StringComparison.Ordinal);
        Assert.Equal((5, 2, 90), (BayUpgrade.DefaultFirstWait.TotalSeconds, BayUpgrade.DefaultRetryInterval.TotalSeconds, BayUpgrade.DefaultRestartTimeout.TotalSeconds));
    }

    // What a page keeps of a read without an answer: over with any greeting answered at that address, also one that names another version or refuses, and with
    // nothing else. At an address of its own, as other tests connect meanwhile.
    [Theory]
    [InlineData(BayWire.ProtocolVersion)]
    [InlineData(BayWire.ProtocolVersion - 1)]
    public async Task AReadWithoutAnAnswerIsOverOnceAnyConnectionHadOne(uint protocol)
    {
        var host = "127.91.0." + protocol;
        using var bay = new FakeLoadoutBay(protocolVersion: protocol, at: System.Net.IPAddress.Parse(host)) { ConnectionsReset = 2 };
        var none = NoAnswerAt.After(await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectAsync(host)), " " + host + " ")!;
        Assert.Equal((true, false), (none.Stands(host), none.Stands("127.91.0.200")));

        // Another one without an answer changes nothing.
        await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectForUpgradeAsync(host));
        Assert.True(none.Stands(host));

        if (protocol == BayWire.ProtocolVersion)
        {
            (await LoadoutBayClient.ConnectAsync(host)).Dispose();
        }
        else
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectAsync(host));
        }

        Assert.False(none.Stands(host));
        Assert.True(NoAnswerAt.After(new LoadoutBayException("It isn't there.") { Unreachable = true }, host)!.Stands(host));
        Assert.Null(NoAnswerAt.After(new LoadoutBayException("Loadout Bay refused it.", BayWire.StatusBusy), host));
    }

    // The longest a request may take is no reason to switch the PS2 off.
    [Fact]
    public void TheMinutesAreThoseOfTheLongestRequest()
    {
        Assert.Contains(" " + (int)LoadoutBayClient.PartitionRepairTimeout.TotalMinutes + " minutes", BaySearch.OnButSilent, StringComparison.Ordinal);
        Assert.All(new[] { BayWaits.RenameFolder, BayWaits.SaveElf, BayWaits.OplMake, BayWaits.BadSector, LoadoutBayClient.PartitionChangeTimeout }, wait => Assert.True(wait < LoadoutBayClient.PartitionRepairTimeout));
        Assert.Equal((true, true, false), (BaySearch.SaysOnButSilent("Nothing was copied: " + Says[..^1] + ", so."), BaySearch.SaysOnButSilent(Says), BaySearch.SaysOnButSilent("Loadout Bay is on.")));
    }

    // After an update the PS2 goes back to its saved Loadout Bay by itself: nobody may switch it off meanwhile.
    [Fact]
    public async Task TheWaitForANewLoadoutBayKeepsItsOwnWords()
    {
        using var held = new ManualResetEventSlim();
        using var bay = new FakeLoadoutBay();
        bay.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
        LoadoutBayClient.GreetingWait.Value = TimeSpan.FromSeconds(1);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.WaitForAsync("127.0.0.1", BayUpgrade.NewTag(), TimeSpan.FromSeconds(1), bay.Port));
        held.Set();

        Assert.Equal(
            "The new Loadout Bay did not answer within 1 seconds: Loadout Bay did not answer within 1 seconds. "
                + "The PS2 goes back to the Loadout Bay saved on it by itself within about 3 minutes; Connect again then.",
            error.Message);
    }

    // What to do takes the panel's three lines nearly whole, so after it stands only that the backups stay; the button is beside them.
    [Theory]
    [InlineData(1, 0, "Its backup stays.")]
    [InlineData(3, 0, "Their backups stay.")]
    [InlineData(3, 1, "2 of the 3 have backups.")]
    [InlineData(3, 2, "1 of the 3 has a backup.")]
    public void SavesNotPutBackSayShortlyThatTheirBackupsStay(int of, int forGood, string told)
    {
        var link = new CardNewsLink(CardNewsLinkKind.PutBack, "Put them back")
        {
            Saves = [.. Enumerable.Range(0, of - forGood).Select(i => ("BASLUS-2031" + i, "hash"))],
            Others = [.. Enumerable.Range(0, forGood).Select(i => ("Save " + i, true))],
        };
        Assert.Equal(Says + " " + told, CardTexts.NotPutBack(link, new CardNews(CardNewsKind.Error, "x", "y"), Silent).Detail);
    }

    // No page has older words of its own over it: that the PS2 didn't answer, isn't on, or that the connection was lost.
    [Fact]
    public void EveryPagesWordsForItAreThese()
    {
        var card = "memory card 1";
        var link = new CardNewsLink(CardNewsLinkKind.PutBack, "Put them back");
        foreach (var said in new[]
        {
            CardTexts.CardNotRead(card, Silent), CardTexts.CardNotRead(card, new CardReadLostException(Silent)), OplHddCard.Why(Silent),
            CardTexts.NotPutBack(link, new CardNews(CardNewsKind.Error, "x", "y"), Silent).Detail,
            CardTexts.NotPutBack(link, new CardNews(CardNewsKind.Error, "x", "y"), new CardReadLostException(Silent)).Detail,
            FilesTexts.PlacesNotRead(Silent).Detail, FilesTexts.FolderNotRead(Place.Stick, string.Empty, Silent).Detail, FilesTexts.LookFailed(Silent).Detail,
        })
        {
            Assert.True(BaySearch.SaysOnButSilent(said), said);
            Assert.DoesNotContain("didn't answer", said, StringComparison.Ordinal);
            Assert.DoesNotContain("was lost", said, StringComparison.Ordinal);
        }

        foreach (var news in new[] { FilesTexts.PlacesNotRead(Silent), FilesTexts.FolderNotRead(Place.Stick, string.Empty, Silent), FilesTexts.LookFailed(Silent) })
        {
            Assert.Equal((CardNewsKind.Error, "Loadout Bay doesn't answer", Says), (news.Kind, news.Headline, news.Detail));

            // The next Connect that goes well ends it, on every tab, and reads the Files tab's places again.
            Assert.True(SetupTexts.SaysLost(news.Headline, news.Detail));
            Assert.True(FilesTexts.IsConnectionLost(new SetupCard(news.Headline, news.Detail, [])));
        }

        // With no room beside it for where the backup is: the news' link puts it back.
        Assert.Equal(Says + " Its backup stays.", CardTexts.CardNotBack("OPL's card for Kingdom Hearts II", Says).Detail);
        var readAt = new DateTimeOffset(new DateTime(2026, 12, 26, 19, 5, 0, DateTimeKind.Local));
        Assert.Equal(("Loadout Bay doesn't answer", Says), SetupTexts.ReadFailed(Silent, null));
        Assert.Equal(("Loadout Bay doesn't answer", Says + " The page shows what Loadout read at 19:05."), SetupTexts.ReadFailed(Silent, readAt));
        Assert.Equal(SetupTexts.ReadFailed("It failed.", readAt), SetupTexts.ReadFailed(new LoadoutBayException("It failed."), readAt));
    }
}
