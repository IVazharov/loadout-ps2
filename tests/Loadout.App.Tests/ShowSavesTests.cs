using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Library;

namespace Loadout.App;

/// <summary>Show its saves, first in the menu of a game on Installed Games: PS2 Setup's Memory cards tab with the card it saves on, and its newest save there.</summary>
public sealed class ShowSavesTests
{
    [Fact]
    public Task AGamesCardAndItsNewestSaveAreSelected() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        var tab = setup.MemoryCards;
        await Ps2Tests.Connect(app);
        InstalledGameRow Game(string title) => games.Games.Single(game => game.Title == title);
        async Task Show(string title)
        {
            app.Main.SelectedPage = app.Main.Pages[0];
            games.SetSelection([Game(title)]);
            Assert.True(games.CanShowSaves);
            games.ShowSavesCommand.Execute(null);
            Assert.Same(setup, app.Main.SelectedPage.Content);
            Assert.True(setup.ShowsCardsTab);
        }

        // One game at a time, whole, and of the PS2 that is connected.
        Assert.False(games.CanShowSaves);
        games.SetSelection([Game("One"), Game("Two")]);
        Assert.False(games.CanShowSaves);

        // The page connects first: then its card on the memory card in the PS2, the save selected by the panel.
        await Show("Mythic");
        await Ui.Until(() => tab.TakeUnusedToShow());
        Assert.Equal((CardList.SlotKey(0), "BASLUS-20675SAVE"), (tab.SelectedCard?.Key, tab.TakeSaveToShow()?.FolderName));
        await Ui.Until(() => app.Main.BayTurn.Holder is null && setup.IsIdle);

        // Its card on the PS2's hard disk, read whole before its save is known; what Find a save hides is shown again.
        await Show("One");
        await Ui.Until(() => tab.TakeUnusedToShow());
        Assert.Equal((CardList.OplKey("SLUS_999.01_0"), Newest), (tab.SelectedCard?.Key, tab.TakeSaveToShow()?.FolderName));
        tab.SaveFilter = "nothing like it";
        Assert.Empty(tab.Saves);
        await Show("One");
        await Ui.Until(() => tab.TakeUnusedToShow());
        Assert.Equal((string.Empty, Newest), (tab.SaveFilter, tab.TakeSaveToShow()?.FolderName));

        // None: the card's row, and the page says so.
        await Show("Two");
        await Ui.Until(() => tab.TakeUnusedToShow() && setup.ShownStatus.Headline == "No save of Two on the PS2's memory cards");
        Assert.Equal((CardList.SlotKey(0), null, StatusKind.Idle), (tab.SelectedCard?.Key, tab.TakeSaveToShow(), setup.ShownStatus.Kind));
    });

    // The person selects a card, or leaves the tab, while it is still read: nothing takes the list from them afterwards.
    [Fact]
    public Task WhatThePersonDoesMeanwhileStays() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, tab) = (app.Main.Installed, app.Main.Setup.MemoryCards);
        await Ps2Tests.Connect(app);
        games.SetSelection([games.Games.Single(game => game.Title == "One")]);
        games.ShowSavesCommand.Execute(null);
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[5];
        await Ui.Until(() => tab.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnHdd && card.Read is not null) && tab.SelectedCard is not null && app.Main.BayTurn.Holder is null);
        Assert.False(tab.TakeUnusedToShow());
        Assert.Equal(CardList.SlotKey(0), tab.SelectedCard?.Key);
    });

    // PS2 Setup shows another PS2, which has the game and a card of its own for it too: the page connects to the list's own first, and the other's
    // card is never shown as the game's.
    [Fact]
    public Task AnotherPs2sCardsAreNotTheGames() => Ui.Run(async () =>
    {
        using var first = With(out var other);
        first.ConsoleInfo = first.ConsoleInfo.Replace("console_id=0123456789ABCDEF", "console_id=FEDCBA9876543210", StringComparison.Ordinal);
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, other)) { AskText = TestApp.AddsIt };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        setup.ShowsCardsTab = true;
        await Ui.Until(() => setup.MemoryCards.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnHdd && card.Read is not null) && setup.IsIdle && app.Main.BayTurn.Holder is null);
        app.Main.Settings.Host = host;
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        games.SetSelection([games.Games.Single(game => game.Title == "One")]);
        games.ShowSavesCommand.Execute(null);
        await Ui.Until(() => setup.MemoryCards.TakeUnusedToShow());
        Assert.Equal(host, setup.Snapshot!.Host);
        Assert.Equal(CardList.OplKey("SLUS_999.01_0"), setup.MemoryCards.SelectedCard?.Key);
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("No save of", StringComparison.Ordinal) || line.Contains("isn't on the PS2", StringComparison.Ordinal));
    });

    // Played after PS2 Setup read the PS2, then Connect again on one page alone, or on none, as nothing asks for it: the cards are read again
    // before anything is said of the game's saves, though OPL's card has the size and time it had.
    [Theory]
    [InlineData("One", CardFixtureBuilder.Save1, "Installed Games")]
    [InlineData("Mythic", "BASLUS-20675SAVE", "Installed Games")]
    [InlineData("One", CardFixtureBuilder.Save1, "none")]
    [InlineData("Mythic", "BASLUS-20675SAVE", "none")]
    [InlineData("One", CardFixtureBuilder.Save1, "Apps")]
    [InlineData("One", CardFixtureBuilder.Save1, "PS2 Setup")]
    public Task ASaveMadeSinceTheTabsReadIsFound(string title, string save, string connectAgainOn) => Ui.Run(async () =>
    {
        const string Card = "SLUS_999.01_0.bin", Path = "hdd0:+OPL/VMC/" + Card;
        using var ps2 = With(out var host);
        var (played, slot) = (ps2.PathFiles[Path], ps2.Cards[0]);
        ps2.Files[(BayFolder.Vmc, Card)] = ps2.PathFiles[Path] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty);
        ps2.Cards[0] = new FakeCard();

        // Another card, which comes before it in the background read, as the games do.
        ps2.Files[(BayFolder.Vmc, "SLUS_200.02_0.bin")] = ps2.PathFiles["hdd0:+OPL/VMC/SLUS_200.02_0.bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        var tab = setup.MemoryCards;
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages[4];
        await Ui.Until(() => !app.Main.Apps.IsBusy && app.Main.BayTurn.Holder is null);
        await ReadCards(app);
        app.Main.SelectedPage = app.Main.Pages[0];

        ps2.Files[(BayFolder.Vmc, Card)] = ps2.PathFiles[Path] = played;
        ps2.Cards[0] = slot;
        IDisposable? before = null;
        switch (connectAgainOn)
        {
            case "Installed Games":
                await Ps2Tests.Connect(app);
                break;
            case "Apps":
                app.Main.SelectedPage = app.Main.Pages[4];
                app.Main.Apps.RefreshCommand.Execute(null);
                await Ui.Until(() => !app.Main.Apps.IsBusy && app.Main.BayTurn.Holder is null);
                break;
            case "PS2 Setup":
                // Its own read is over, and what the cards hold is still to be read: another page's work comes first.
                app.Main.SelectedPage = app.Main.Pages[5];
                setup.ConnectCommand.Execute(null);
                before = await app.Main.BayTurn.TakeAsync(BayUse.Artwork, CancellationToken.None);
                await Ui.Until(() => setup.IsIdle);
                break;
        }

        app.Main.SelectedPage = app.Main.Pages[0];
        games.SetSelection([games.Games.Single(game => game.Title == title)]);
        games.ShowSavesCommand.Execute(null);
        await Ui.Idle();
        before?.Dispose();
        await Ui.Until(() => tab.TakeUnusedToShow());
        Assert.Equal(save, tab.TakeSaveToShow()?.FolderName);
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("No save of", StringComparison.Ordinal));
    });

    // That read fails, as the PS2 went off, or into the game: said in red, and nothing of the game's saves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhereTheCardsCantBeReadAgainThatIsSaid(bool connectsAgain) => Ui.Run(async () =>
    {
        // Not disposed at the end: it goes off below.
        var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await Ps2Tests.Connect(app);
        await ReadCards(app);
        app.Main.SelectedPage = app.Main.Pages[0];
        if (connectsAgain)
        {
            await Ps2Tests.Connect(app);
        }

        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        ps2.Dispose();
        games.SetSelection([games.Games.Single(game => game.Title == "Two")]);
        games.ShowSavesCommand.Execute(null);
        await Ui.Until(() => setup.ShownStatus.Headline.Contains("memory cards", StringComparison.Ordinal));
        Assert.Equal((StatusKind.Error, "Couldn't read the memory cards"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));
        Assert.False(setup.MemoryCards.TakeUnusedToShow());
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("No save of", StringComparison.Ordinal));
    });

    // PS2 Setup's Memory cards tab shown, until it has read what is on every card.
    private static async Task ReadCards(TestApp app)
    {
        var setup = app.Main.Setup;
        app.Main.SelectedPage = app.Main.Pages[5];
        setup.ShowsCardsTab = true;
        await Ui.Until(() => setup.MemoryCards.Rows.OfType<CardItem>().Where(card => card.Kind == CardItemKind.OplOnHdd).Select(card => card.Read is not null).DefaultIfEmpty(false).All(read => read)
            && setup.IsIdle && app.Main.BayTurn.Holder is null);
    }

    private const string Newest = CardFixtureBuilder.Save1;

    // One has its own card with its save among others, Mythic a save on memory card 1, Two neither.
    private static FakeLoadoutBay With(out string host)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        ps2.Games = [("PP.SLUS-99901.HDL.One", BayGameTests.Synthetic("One", "SLUS_999.01")), ps2.Games[1], ("PP.SLUS-20675.HDL.Mythic", BayGameTests.Synthetic("Mythic", "SLUS_206.75"))];
        ps2.PathFolders.Add("hdd0:+OPL/VMC");
        ps2.Files[(BayFolder.Vmc, "SLUS_999.01_0.bin")] = ps2.PathFiles["hdd0:+OPL/VMC/SLUS_999.01_0.bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        ps2.Files[(BayFolder.Cfg, "SLUS_999.01.cfg")] = Encoding.ASCII.GetBytes("$VMC_0=SLUS_999.01_0\r\n");
        return ps2;
    }
}
