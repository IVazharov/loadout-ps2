using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Loadout.App.Controls;
using Loadout.Artwork;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.App;

/// <summary>What the pages say once they have done their work, and which of their buttons is the amber one: the next step, or none.</summary>
public sealed class CalmPagesTests
{
    // The Artwork page: Download is amber until each game was looked for, then Send until it is sent; and a PC without the internet is told so.
    [Fact]
    public Task ArtworkSaysWhatItFoundAndWhenItCouldntLook() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Artwork = (_, _) => throw new HttpRequestException("No such host is known.") };
        await Ps2Tests.Connect(app);
        var art = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(page => page.Content == art);
        Assert.Equal(("2 GAMES · 0 WITH ARTWORK", true, false), (art.Summary, art.DownloadIsPrimary, art.SendIsPrimary));
        Assert.All(art.Games, game => Assert.Equal(("Not looked for yet", null), (game.Has, game.Tip)));

        art.DownloadCommand.Execute(null);
        await Ui.Until(() => art.IsIdle && art.Status.Kind != StatusKind.Idle);
        Assert.Equal((StatusKind.Warn, "Couldn't look for artwork"), (art.Status.Kind, art.Status.Headline));
        Assert.All(art.Games, game => Assert.Equal("Not looked for yet", game.Has));
        Assert.True(art.DownloadIsPrimary);

        // One has a cover online, the other nothing.
        app.Artwork = (disc, kind) => kind == OplArtKind.Cover && disc.Canonical == "SLUS-20001" ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null;
        art.DownloadCommand.Execute(null);
        await Ui.Until(() => art.IsIdle && art.Status.Kind == StatusKind.Ok);
        Assert.Equal(("Found artwork for 1 game", "1 has none online. Send to PS2 puts it on the PS2."), (art.Status.Headline, art.Status.Detail));
        Assert.Equal(["1 picture", "None online"], art.Games.Select(game => game.Has).Order(StringComparer.Ordinal));
        Assert.Equal(("2 GAMES · 1 WITH ARTWORK", false, true), (art.Summary, art.DownloadIsPrimary, art.SendIsPrimary));

        // Sent, nothing is left to do; until a look finds more.
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        art.SendCommand.Execute(null);
        await Ui.Until(() => art.IsIdle && art.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.Equal((StatusKind.Ok, "Open the game list in OPL to see it. 1 game has none online."), (art.Status.Kind, art.Status.Detail));
        Assert.Equal((false, false), (art.DownloadIsPrimary, art.SendIsPrimary));
        app.Artwork = (_, kind) => kind == OplArtKind.Icon ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null;
        art.DownloadCommand.Execute(null);
        await Ui.Until(() => art.IsIdle && art.Status.Headline == "Found artwork for 2 games");
        Assert.True(art.SendIsPrimary);
    });

    // What a look found is written into the rows that stand there: the column grows with them. "5 pictures, 1 yours" was cut in the width of "Not looked for yet".
    [Fact]
    public Task WhatThisPcHasIsNeverCut() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var art = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(page => page.Content == art);
        await Ui.Until(() => art.Games.Count == 2);
        using var view = new PageView(art, app.Main);
        var list = view.Named<ListView>("Games and their artwork");
        Assert.Equal(2, Cells("Not looked for yet").Count());

        const string Most = "10 pictures, 10 yours";
        foreach (var row in art.Games)
        {
            row.Update(new ArtworkRow(row.DiscId, row.Title, null, Most, null));
        }

        await Task.Delay(400);
        await Ui.Idle();
        view.LayOut();
        var column = ((GridView)list.View).Columns.Single(each => TableColumns.GetId(each) == "cache");
        var cells = Cells(Most).ToList();
        Assert.Equal(2, cells.Count);
        foreach (var cell in cells)
        {
            var whole = TextProbe.Like(cell).WidthOf(cell.Text);
            Assert.True(column.ActualWidth - 12 >= whole, $"{column.ActualWidth} less 12 of {whole}");
        }

        IEnumerable<TextBlock> Cells(string text) => PageView.Under<TextBlock>(list).Where(each => each.Text == text);
    });

    // Connect is the next step until the list is the PS2's own, and of the toolbar's and the card's one is amber; the panel then doesn't say again what the header says.
    [Fact]
    public Task ConnectIsPlainOnceConnectedAndAmberAgainWhenItFails() => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, apps) = (app.Main.Installed, app.Main.Apps);
        var setup = app.Main.Setup;
        Assert.Equal((false, true), (games.ConnectIsPrimary, games.ShowsConnectButtons));
        Assert.Equal((false, true), (apps.ConnectIsPrimary, apps.ShowsEmpty && apps.ShowsConnectButtons));
        app.Main.SelectedPage = app.Main.Pages.First(page => page.Content == setup);
        Assert.Equal((false, true), (setup.ConnectIsPrimary, setup.ShowsEmpty && setup.ShowsConnectButtons));
        setup.ShowsFilesTab = true;
        Assert.Equal((false, 1), (setup.ConnectIsPrimary, setup.Files.CardButtons.Count(button => button.IsPrimary)));
        setup.ShowsCardsTab = true;
        await Ui.Until(() => setup.MemoryCards.Rows.Count > 0);
        Assert.Equal(!setup.MemoryCards.EmptyState.ShowsConnect, setup.ConnectIsPrimary);
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        Assert.False(games.ConnectIsPrimary);
        Assert.Equal(("Connected to the PS2", "Loadout Bay " + ProductInfo.Version), (games.Status.Headline, games.Status.Detail));
        Assert.StartsWith("2 GAMES · ", games.Summary, StringComparison.Ordinal);
        Assert.Contains(app.Log.Recent, line => line.Contains("2 games on the PS2 at " + host + ", ", StringComparison.Ordinal));

        app.Main.SelectedPage = app.Main.Pages.First(page => page.Content == apps);
        await Ui.Until(() => apps.IsIdle && apps.Bay is not null && app.Main.BayTurn.Holder is null);
        Assert.False(apps.ConnectIsPrimary);

        // The details panel shows the first app, whatever it is.
        Assert.Same(apps.Apps.FirstOrDefault(), apps.SelectedApp);
        Assert.NotNull(apps.SelectedApp);

        ps2.Dispose();
        apps.RefreshCommand.Execute(null);
        await Ui.Until(() => apps.IsIdle && apps.Status.Kind == StatusKind.Error);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind == StatusKind.Error);
        Assert.Equal((true, true), (games.ConnectIsPrimary, apps.ConnectIsPrimary));
    });

    [Fact]
    public Task ReadDriveIsPlainOnceItIsRead() => Ui.Run(async () =>
    {
        var (drive, other) = (TestApp.Drive("STICK", 0x1111), TestApp.Drive("OTHER", 0x2222, "NTFS"));
        using var app = new TestApp(before => before.SetupStore.Save(DriveSetup.For(drive, DriveDevice.UsbPort, DriveLoader.Opl)), drive, other);
        app.Main.Target.Pick(drive.Key);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Status.Kind == StatusKind.Ok);
        Assert.Equal(("Read " + drive.Letter, drive.FileSystem + " · for OPL"), (page.Status.Headline, page.Status.Detail));
        Assert.False(page.ReadIsPrimary);
        Assert.Equal("0 GAMES", page.Summary);
        Assert.Equal("Select a game to change its title or settings.", page.EditorHint);

        // Another drive, which wasn't read: its page asks for that.
        app.Main.Target.Pick(other.Key);
        await Ui.Until(() => page.Status.Kind == StatusKind.Warn);
        Assert.True(page.ReadIsPrimary);
        Assert.Empty(page.Summary);
    });

    // One button in both looks: the one with the keyboard keeps it.
    [Fact]
    public Task AButtonTurnsAmberAndBack() => Ui.Run(() =>
    {
        var (button, amber, plain) = (new Button(), new Style(typeof(Button)), new Style(typeof(Button)));
        button.Resources["PrimaryButton"] = amber;
        button.Resources[typeof(Button)] = plain;
        Buttons.SetIsPrimary(button, true);
        Assert.Same(amber, button.Style);
        Buttons.SetIsPrimary(button, false);
        Assert.Same(plain, button.Style);
    });

    // "Put on the hard disk…" while PS2 Setup changes the PS2: off from the moment the job begins, as the page is told of it, not only when it is asked.
    [Fact]
    public Task PutOnTheHardDiskIsOffAsSoonAsAJobOfPs2SetupBegins() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.ConsoleInfo += "bay=mass0:/loadout-bay.elf\n";
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true };
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Card is not null && card.Read?.Saves.Count == 1);
        await Ui.Until(() => Card() is not null && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 1);
        tab.SelectSaves([tab.Saves[0]]);
        var games = app.Main.Installed;
        await Ui.Until(() => games.OffersPutBay && games.CanPutBay && app.Main.BayTurn.Holder is null);
        var shown = true;
        var duringTheJob = new List<bool>();
        games.PropertyChanged += (_, e) => shown = e.PropertyName is nameof(games.CanPutBay) ? games.CanPutBay : shown;
        ps2.BeforeCommand = _ =>
        {
            if (tab.JobRuns)
            {
                lock (duringTheJob)
                {
                    duringTheJob.Add(shown);
                }
            }
        };
        tab.DeleteItem.Run.Execute(null);
        await Ui.Until(() => !tab.JobRuns && !Ps2Tests.HasSave(ps2));
        ps2.BeforeCommand = null;
        await Ui.Until(() => app.Main.BayTurn.Holder is null && games.CanPutBay);
        Assert.True(shown);
        Assert.NotEmpty(duringTheJob);
        Assert.DoesNotContain(true, duringTheJob);
    });
}
