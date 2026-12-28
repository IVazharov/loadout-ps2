using Loadout.Bay;
using Loadout.Core;
using Loadout.Library;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>
/// The Memory cards tab's background read (CardContentsReader), against FakeLoadoutBay and a real BayTurn: the shown OPL card
/// first, then the installed games, the other OPL cards and the icons; giving way to a page between two requests, its
/// connection closed before the turn goes back, and going on once the turn is free, nothing done read again; and stopped.
/// </summary>
public sealed class CardContentsReaderTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private const string Vmc = "hdd0:+OPL/VMC";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-contents-").FullName;

    private readonly BayTurn _turn = new();

    public void Dispose() => TempDirectory.Delete(_root);

    // One game's OPL settings that the PS2 can't read to their end: its card isn't known, and everything else still comes.
    [Fact]
    public async Task AGamesSettingsThatStayShortDontEndTheRead()
    {
        using var bay = Bay();
        bay.FailReads("Cfg/SLUS_210.05.cfg", 0);
        var found = new List<CardContentsFound>();

        await Reader(bay, new CardContentsWork(Vmc, ["A", "B"], [await RowsAsync(bay), []], ReadGames: true)).RunAsync(found.Add, CancellationToken.None).WaitAsync(Limit);

        Assert.Equal(
            ["A", "games", "B", "mc|1 BASLUS-21005KH2S00", "opl|A BASLUS-20312FFX00", "opl|B BASLUS-21005KH2S01"],
            found.Select(Named));
        Assert.All(Assert.IsType<GamesFound>(found[1]).Games, game => Assert.Null(game.NamedCard));
    }

    // OPL's own Configure VMC set a card in a game's settings after Installed Games had read them. Connect again on the
    // tab reads them again, and Installed Games' row follows; a row nothing changed for stays the very one, so its selection does.
    [Fact]
    public async Task AConnectReadsTheGamesAgainAndInstalledGamesRowsFollow()
    {
        using var bay = Bay();
        InstalledGameRow[] rows;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            rows = [.. (await BayLibrary.WithMemoryCardsAsync(client, Disk, await client.ListGamesAsync(), CancellationToken.None)).Games];
        }

        var row = Assert.Single(rows);
        Assert.Equal(("B", (string?)null), (row.MemoryCard!.Card, row.MemoryCard.Card2));
        Assert.Same(row, CardGames.Followed(row, (await GamesAsync()).Rows));

        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=B\r\n$VMC_1=A\r\n"u8.ToArray();
        var games = await GamesAsync();
        Assert.Equal(["Loadout test game"], CardUse.Of("A", new CardGames(games.Games, games.Unread)).Users.Select(user => user.Title));
        var now = CardGames.Followed(row, games.Rows);
        Assert.Equal(("B", "A"), (now.MemoryCard!.Card, now.MemoryCard.Card2));
        Assert.Equal(row with { MemoryCard = now.MemoryCard }, now);

        // Its modes set on the TV too.
        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=B\r\n$VMC_1=A\r\n$Compatibility=4\r\n$DMA=2\r\n"u8.ToArray();
        now = CardGames.Followed(now, (await GamesAsync()).Rows);
        Assert.Equal(("3", "MDMA 2"), (now.ModesLabel, now.TransferLabel));

        // Settings that don't read any more: the row's card isn't known any more either, so no card is called unused by it.
        bay.FailReads("Cfg/SLUS_210.05.cfg", 0);
        now = CardGames.Followed(now, (await GamesAsync()).Rows);
        Assert.Equal((null, null), (now.MemoryCard, now.Opl));

        // A game that read doesn't have, as one removed meanwhile, and one installed twice under the same ID, each by its partition.
        Assert.Same(row, CardGames.Followed(row, []));
        Assert.Same(row, CardGames.Followed(row, [row with { PartitionName = "PP.OTHER", MemoryCard = null }]));

        async Task<GamesFound> GamesAsync()
        {
            var found = new List<CardContentsFound>();
            await Reader(bay, new CardContentsWork(Vmc, ["A"], [], ReadGames: true)).RunAsync(found.Add, CancellationToken.None).WaitAsync(Limit);
            return Assert.Single(found.OfType<GamesFound>());
        }
    }

    // Cards that share a card name each other's games in a list of their own: the same titles are no change.
    [Fact]
    public void ARowWhoseCardIsSharedAsBeforeStaysTheVeryOne()
    {
        InstalledGameRow Row(params string[] others) =>
            new("PP.SLUS-21005.HDL.KH2", "Kingdom Hearts II", "SLUS-21005", 0, 0, 0, 0, 0, MemoryCard: new MemoryCardStatus(MemoryCardKind.Present, "B", 8 << 20, others));
        var row = Row("Jak 3");

        Assert.Same(row, CardGames.Followed(row, [Row("Jak 3")]));
        Assert.Equal(["Bionicle", "Jak 3"], CardGames.Followed(row, [Row("Bionicle", "Jak 3")]).MemoryCard!.SharedWith);
    }

    [Theory]
    [InlineData(2, true, true, true)]
    [InlineData(2, true, false, true)]
    [InlineData(2, false, true, false)]
    [InlineData(2, false, false, true)]
    [InlineData(0, true, false, false)]
    [InlineData(0, true, true, false)]
    public void TheGamesAreReadAtEachConnectForOplsCards(int oplCards, bool connect, bool known, bool reads) =>
        Assert.Equal(reads, CardContentsWork.ReadsGames(oplCards, connect, known));

    [Fact]
    public async Task TheShownOplCardComesFirstThenTheGamesTheOtherCardsAndTheIcons()
    {
        using var bay = Bay();
        var work = new CardContentsWork(Vmc, ["A", "B"], [await RowsAsync(bay), []], ReadGames: true);
        var reader = Reader(bay, work);
        reader.Prefer("B");
        var found = new List<CardContentsFound>();

        await reader.RunAsync(found.Add, CancellationToken.None).WaitAsync(Limit);

        Assert.Equal(
            ["B", "games", "A", "mc|1 BASLUS-21005KH2S00", "opl|B BASLUS-21005KH2S01", "opl|A BASLUS-20312FFX00"],
            found.Select(Named));
        var games = Assert.IsType<GamesFound>(found[1]).Games;
        Assert.Equal([("SLUS-21005", "Loadout test game", "B")], games.Select(game => (game.Id.Canonical, game.Title, game.NamedCard)));
        Assert.Empty(Assert.IsType<GamesFound>(found[1]).Unread);
        Assert.Equal(["Loadout test 3"], Assert.IsType<OplCardFound>(found[0]).Read.Saves.Select(row => row.Sys!.Title));
        Assert.All(found.OfType<IconFound>(), icon => Assert.Equal(IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, null, CardContentsReader.IconSize).Length, icon.Still.Length));
        Assert.Null(_turn.Holder);

        // The icons are kept on this PC: read again, none is asked of Loadout Bay.
        var again = new List<CardContentsFound>();
        bay.PathReads.Clear();
        await Reader(bay, work).RunAsync(again.Add, CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(found.OfType<IconFound>().Select(icon => icon.Still), again.OfType<IconFound>().Select(icon => icon.Still));
        Assert.DoesNotContain(bay.PathReads, read => read.Path.EndsWith("/list.ico", StringComparison.Ordinal));
    }

    // A game whose OPL settings the PS2 can't read to their end is told, not dropped: its card isn't known.
    [Fact]
    public async Task AGameWhoseSettingsCantBeReadIsTold()
    {
        using var bay = Bay();
        bay.FailReads("Cfg/SLUS_210.05.cfg", 4);
        var found = new List<CardContentsFound>();

        await Reader(bay, new CardContentsWork(Vmc, ["A"], [[], []], ReadGames: true)).RunAsync(found.Add, CancellationToken.None).WaitAsync(Limit);

        var games = Assert.Single(found.OfType<GamesFound>());
        Assert.Equal("Loadout test game", Assert.Single(games.Unread));
        Assert.Null(Assert.Single(games.Games).NamedCard);
    }

    [Fact]
    public async Task ItGivesWayToAPageOnceTheCardItListsIsListedAndGoesOnOnceTheTurnIsFree()
    {
        using var bay = Bay();
        var work = new CardContentsWork(Vmc, ["A", "B"], [await RowsAsync(bay), []], ReadGames: false);
        var reader = Reader(bay, work);
        var found = new List<CardContentsFound>();
        var page = new TaskCompletionSource<Task<IDisposable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == Vmc + "/A.bin" && !page.Task.IsCompleted)
            {
                page.TrySetResult(_turn.TakeAsync(BayUse.CardJob, CancellationToken.None));
            }
        };

        var run = reader.RunAsync(found.Add, CancellationToken.None);
        using (await (await page.Task.WaitAsync(Limit)).WaitAsync(Limit))
        {
            // The card it was reading is told whole; then it let go of its connection: the page's own goes through.
            Assert.Equal(["A"], found.Select(Named));
            Assert.False(run.IsCompleted);
            bay.BeforePathRequest = null;
            using var own = await LoadoutBayClient.ConnectAsync(Host, bay.Port).WaitAsync(Limit);
            Assert.NotNull(await own.GetCardInfoAsync().WaitAsync(Limit));
        }

        await run.WaitAsync(Limit);

        Assert.Equal(["A", "B", "mc|1 BASLUS-21005KH2S00", "opl|A BASLUS-20312FFX00", "opl|B BASLUS-21005KH2S01"], found.Select(Named));
        Assert.Null(_turn.Holder);
    }

    [Fact]
    public async Task ItGivesWayAfterTheGamesStepAndAfterAnIcon()
    {
        using var bay = Bay();
        bay.Cards[0] = new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")).WithSave(Save("BASLUS-20312FFX00", "Loadout test 4"));
        var work = new CardContentsWork(Vmc, ["A"], [await RowsAsync(bay), []], ReadGames: true);
        var found = new List<CardContentsFound>();
        var asks = new List<TaskCompletionSource<Task<IDisposable>>>();
        var games = new TaskCompletionSource<Task<IDisposable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var icon = new TaskCompletionSource<Task<IDisposable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandListGames && !games.Task.IsCompleted)
            {
                games.TrySetResult(_turn.TakeAsync(BayUse.CardJob, CancellationToken.None));
            }
        };
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mc0:/BASLUS-21005KH2S00/list.ico" && !icon.Task.IsCompleted)
            {
                icon.TrySetResult(_turn.TakeAsync(BayUse.CardJob, CancellationToken.None));
            }
        };

        var run = Reader(bay, work).RunAsync(found.Add, CancellationToken.None);

        // Asked for during the games step: the games are told, then it gives way.
        using (await (await games.Task.WaitAsync(Limit)).WaitAsync(Limit))
        {
            Assert.Equal(["A", "games"], found.Select(Named));
        }

        // Asked for during an icon: that icon is told, then it gives way; the other comes once the turn is free.
        using (await (await icon.Task.WaitAsync(Limit)).WaitAsync(Limit))
        {
            Assert.Equal(["A", "games", "mc|1 BASLUS-21005KH2S00"], found.Select(Named));
            Assert.False(run.IsCompleted);
        }

        await run.WaitAsync(Limit);
        Assert.Equal(["A", "games", "mc|1 BASLUS-21005KH2S00", "mc|1 BASLUS-20312FFX00", "opl|A BASLUS-20312FFX00"], found.Select(Named));
    }

    [Fact]
    public async Task IconsKeptOnThisPcAreReadOffTheUiThreadOneAtATime()
    {
        using var bay = Bay();
        var card = new FakeCard();
        foreach (var at in Enumerable.Range(0, 4))
        {
            card.WithSave(Save("BASLUS-2100" + at + "KEPT", "Loadout test kept " + at));
        }

        bay.Cards[0] = card;
        var work = new CardContentsWork(null, [], [await RowsAsync(bay), []], ReadGames: false);
        await Reader(bay, work).RunAsync(_ => { }, CancellationToken.None).WaitAsync(Limit);

        // Every icon kept now: read again on a UI thread of its own, which gets its turn back between two icons, rather than
        // reading them all in one go on it.
        using var ui = new OneThread();
        var icons = 0;
        var otherWorkAt = -1;
        await ui.Run(() => Reader(bay, work).RunAsync(
            found =>
            {
                Assert.Equal(ui.ThreadId, Environment.CurrentManagedThreadId);
                if (found is IconFound && ++icons == 1)
                {
                    ui.Post(_ => otherWorkAt = icons, null);
                }
            },
            CancellationToken.None)).WaitAsync(Limit);

        Assert.Equal(4, icons);
        Assert.InRange(otherWorkAt, 1, 3);
    }

    [Fact]
    public async Task StoppingItEndsItAndLetsGoOfTheTurn()
    {
        using var bay = Bay();
        var reader = Reader(bay, new CardContentsWork(Vmc, ["A", "B"], [], ReadGames: false));
        using var stop = new CancellationTokenSource();
        var found = new List<CardContentsFound>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.RunAsync(
            news =>
            {
                found.Add(news);
                stop.Cancel();
            },
            stop.Token).WaitAsync(Limit));

        Assert.Single(found);
        Assert.Null(_turn.Holder);
    }

    [Fact]
    public async Task NothingToReadTakesNoTurn()
    {
        var reader = new CardContentsReader(_turn, _ => throw new InvalidOperationException("Nothing connects."), Cache(), new CardContentsWork(null, [], [[], []], ReadGames: false));
        using var hold = await _turn.TakeAsync(BayUse.Setup, CancellationToken.None);

        await reader.RunAsync(_ => throw new InvalidOperationException("Nothing is found."), CancellationToken.None).WaitAsync(Limit);
    }

    [Fact]
    public async Task ASaveWhoseListIconIsntAnIconIsToldAsHavingNone()
    {
        using var bay = Bay();
        var broken = Save("BASLUS-20312FFX00", "Loadout test 4");
        broken = broken with { Files = [.. broken.Files.Select(file => file.Name == "list.ico" ? file with { Data = [1, 2, 3, 4] } : file)] };
        bay.Cards[0] = new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1")).WithSave(broken);
        var found = new List<CardContentsFound>();

        await Reader(bay, new CardContentsWork(null, [], [await RowsAsync(bay), []], ReadGames: false)).RunAsync(found.Add, CancellationToken.None).WaitAsync(Limit);

        // The list shows no square for it, as for a save without an icon.
        Assert.Equal(["mc|1 BASLUS-20312FFX00 none", "mc|1 BASLUS-21005KH2S00"], found.Select(Named).Order(StringComparer.Ordinal));
    }

    // A Loadout Bay new enough for the tab, a hard disk with one game whose settings name OPL's card B, memory card 1 with a
    // save, and OPL's cards A and B with a save each.
    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk, games: [("PP.SLUS-21005.HDL.Loadout_test", BayGameTests.Synthetic("Loadout test game", "SLUS_210.05"))]);
        bay.Cards[0] = new FakeCard().WithSave(Save("BASLUS-21005KH2S00", "Loadout test 1"));
        bay.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
        bay.PathFiles[Vmc + "/A.bin"] = OplCardWith(Save("BASLUS-20312FFX00", "Loadout test 2"));
        bay.PathFiles[Vmc + "/B.bin"] = OplCardWith(Save("BASLUS-21005KH2S01", "Loadout test 3"));
        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=B\r\n"u8.ToArray();
        bay.Files[(BayFolder.Vmc, "B.bin")] = [1];
        return bay;
    }

    // A save with an icon.sys titled so, its list icon (a box) and some data.
    private static SaveContent Save(string folder, string title)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("list.ico", 1), ("data.bin", 3_000));
        return save with { Files = [.. save.Files.Select(file => file.Name == "list.ico" ? file with { Data = IconFixtures.Box() } : file)] };
    }

    private static byte[] OplCardWith(params SaveContent[] saves) =>
        McChange.Apply(VmcImage.Create(8, Saved), [.. saves.Select(save => new WriteSave(save))]).Image;

    // Memory card 1's saves, as the page's read lists them.
    private static async Task<IReadOnlyList<SaveRow>> RowsAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, CancellationToken.None)).Cards[0].Saves;
    }

    private static string Named(CardContentsFound found) => found switch
    {
        OplCardFound card => card.Name,
        GamesFound => "games",
        IconFound icon => icon.CardKey + " " + icon.Folder,
        NoIconFound none => none.CardKey + " " + none.Folder + " none",
        _ => throw new ArgumentOutOfRangeException(nameof(found)),
    };

    private IconCache Cache() => new(Path.Combine(_root, "icons"));

    private CardContentsReader Reader(FakeLoadoutBay bay, CardContentsWork work) =>
        new(_turn, ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), Cache(), work);
}
