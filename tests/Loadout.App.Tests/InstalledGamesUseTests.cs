using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Library;

namespace Loadout.App;

/// <summary>
/// What Installed Games keeps and says while somebody uses it: the games selected over Connect again, a title typed and not saved, how far a change
/// to a drive is, why a button is off, and the first page of a PS2 without a hard disk.
/// </summary>
public sealed class InstalledGamesUseTests
{
    // "Connect again shows it in the list", said the panel, and then the game was gone from it.
    [Fact]
    public Task ConnectAgainKeepsTheGamesSelected() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { AskText = TestApp.AddsIt };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "Two");
        await Ps2Tests.Connect(app);
        Assert.Equal(("Two", 1), (page.SelectedGame?.Title, list.SelectedItems.Count));
        Assert.True(page.CanEdit);

        list.SelectAll();
        await Ps2Tests.Connect(app);
        Assert.Equal((3, "3 games"), (list.SelectedItems.Count, page.GameLine));

        // Those that are still there.
        ps2.Games = [.. ps2.Games.Where(game => !game.Item1.EndsWith("Two", StringComparison.Ordinal))];
        await Ps2Tests.Connect(app);
        Assert.Equal((2, "2 games"), (list.SelectedItems.Count, page.GameLine));
        ps2.Games = [ps2.Games[0]];
        await Ps2Tests.Connect(app);
        Assert.Equal(("One", 1), (page.SelectedGame?.Title, list.SelectedItems.Count));

        // Another PS2 has other games of these names.
        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        await Ps2Tests.Connect(app);
        Assert.Equal((null, 0), (page.SelectedGame, list.SelectedItems.Count));
    });

    // F5, or another drive plugged in, which reads this one's list again as its free room is another: the title typed was gone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ATitleTypedOnADriveStaysAsItsListIsReadAgain(bool byPlugging) => Ui.Run(async () =>
    {
        var (stick, other) = (Stick(0x5A3C2E01), Stick(0x5A3C2E02));
        using var app = new TestApp(stick);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "Two");
        page.EditorTitle = "Two and a half";
        page.CompatibilityModes[4].IsSet = true;

        await ReadAgain(app, page, () =>
        {
            if (byPlugging)
            {
                app.Drives.Now(stick with { FreeBytes = stick.FreeBytes - (12L << 20) }, other);
                app.Main.Target.Refresh();
            }
            else
            {
                page.ReadCommand.Execute(null);
            }
        });
        Assert.Equal(("Two", 1), (page.SelectedGame?.Title, list.SelectedItems.Count));
        Assert.Equal(("Two and a half", true, true), (page.EditorTitle, page.CompatibilityModes[4].IsSet, page.CanSave));
        Assert.Equal((GamesTexts.StillHere, false), (page.DetailsHelp, page.DetailsHelpIsError));

        if (!byPlugging)
        {
            return;
        }

        // Another drive has none of it, and this one has it again.
        await app.Pick(other);
        await Ui.Until(() => page.Games.Count == 3 && page.Status.Kind != StatusKind.Busy);
        Assert.Equal((null, string.Empty), (page.SelectedGame, page.EditorTitle));
        await app.Pick(stick);
        await Ui.Until(() => page.Games.Count == 3 && page.Status.Kind != StatusKind.Busy);
        Assert.Equal(("Two", "Two and a half"), (page.SelectedGame?.Title, page.EditorTitle));

        // Saved, nothing of it waits.
        page.SaveEditCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Status.Kind != StatusKind.Busy);
        Assert.Equal((StatusKind.Ok, "Saved Two and a half"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal(("Two and a half", false), (page.SelectedGame?.Title, page.IsDirty));
        await ReadAgain(app, page, () => page.ReadCommand.Execute(null));
        Assert.Equal(("Two and a half", false, true), (page.SelectedGame?.Title, page.IsDirty, page.CompatibilityModes[4].IsSet));
        Assert.NotEqual(GamesTexts.StillHere, page.DetailsHelp);
    });

    // One the drive refuses stays typed too.
    [Fact]
    public Task ATitleThatCouldntBeSavedOnADriveStaysTyped() => Ui.Run(async () =>
    {
        var stick = Stick(0x5A3C2E03);
        using var app = new TestApp(stick);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        page.SelectedGame = page.Games.Single(game => game.Title == "Two");
        page.SetSelection([page.SelectedGame]);
        page.EditorTitle = "Another";
        using (new FileStream(Path.Combine(stick.Root, page.SelectedGame.RelativePath), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            page.SaveEditCommand.Execute(null);
            await Ui.Until(() => !page.IsWorking && page.Status.Kind != StatusKind.Busy);
        }

        Assert.NotEqual(StatusKind.Ok, page.Status.Kind);
        Assert.Equal(("Two", "Another", true), (page.SelectedGame?.Title, page.EditorTitle, page.CanSave));
    });

    // Another drive looked at and back: a green "Read X:" stood there while settings files were still written, and green is when a stick is pulled out.
    [Fact]
    public Task BackOnADriveThatIsStillWrittenItsProgressShows() => Ui.Run(async () =>
    {
        var (stick, other) = (Stick(0x5A3C2E04), Stick(0x5A3C2E05));
        var go = new TaskCompletionSource<IReadOnlyList<DriveTarget>>();
        var written = new HashSet<string>();
        using var page = new DriveGamesViewModel(new OperationLog(), _ => true, _ => null, () => DrivesTests.Setup(stick), drive => written.Contains(drive.Key)) { DrivesNow = () => go.Task };
        await page.ShowAsync(stick);
        Assert.Equal((StatusKind.Ok, "Read " + stick.Letter), (page.Status.Kind, page.Status.Headline));
        page.SetSelection([.. page.Games]);
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.SaveCommand.Execute(null);
        Assert.Equal((StatusKind.Busy, "Changing 3 games", "0 of 3"), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        await page.ShowAsync(other);
        Assert.Equal((StatusKind.Ok, "Read " + other.Letter), (page.Status.Kind, page.Status.Headline));
        var back = page.ShowAsync(stick);
        Assert.Equal((StatusKind.Busy, "Changing 3 games", "0 of 3"), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        await back;
        Assert.Equal((StatusKind.Busy, "Changing 3 games", "0 of 3"), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        go.SetResult([stick, other]);
        await Ui.Until(() => !page.IsWorking);
        await Ui.Idle();
        Assert.Equal((StatusKind.Ok, "Changed 3 games"), (page.Status.Kind, page.Status.Headline));

        // Another page writes there: no green either, until it has ended.
        written.Add(stick.Key);
        await page.ShowAsync(stick);
        Assert.Equal((StatusKind.Idle, "Loadout is writing to " + stick.Letter, "Eject it once Loadout has finished."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        written.Clear();
        page.Notify();
        Assert.Equal((StatusKind.Ok, "Read " + stick.Letter), (page.Status.Kind, page.Status.Headline));
        written.Add(stick.Key);
        page.Notify();
        Assert.Equal(StatusKind.Idle, page.Status.Kind);
    });

    // A question can stand for hours: the stick under that letter may be another one by the yes, and its files have the same names.
    [Theory]
    [InlineData("change")]
    [InlineData("remove")]
    [InlineData("card")]
    public Task AnotherStickUnderItsLetterGetsNothing(string what) => Ui.Run(async () =>
    {
        var stick = Stick(0x5A3C2E06);
        using var app = new TestApp(stick);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        var before = Files(stick);
        page.SetSelection([.. page.Games]);
        void Swap() => app.Drives.Now(stick with { VolumeSerial = 0x77777777 });
        app.Confirm = _ =>
        {
            Swap();
            return true;
        };
        app.Choose = _ =>
        {
            Swap();
            return 0;
        };
        if (what == "change")
        {
            page.Several.CompatibilityModes[2].IsSet = true;
            page.Several.SaveCommand.Execute(null);
        }
        else
        {
            (what == "remove" ? page.RemoveCommand : page.GiveCardsCommand).Execute(null);
        }

        await Ui.Until(() => !page.IsWorking && app.Questions.Count == 1);
        await app.Settled();
        Assert.Equal(before, Files(stick));
        var said = what switch { "change" => "No game was changed", "remove" => "Nothing was removed", _ => "No memory card was made" };
        Assert.Contains(app.Log.Recent, line => line.Contains(said, StringComparison.Ordinal) && (what == "change" || line.Contains("isn't plugged in any more.", StringComparison.Ordinal)));
        if (what != "change")
        {
            return;
        }

        // The right one again: the change is still there to save.
        app.Drives.Now(stick);
        app.Main.Target.Refresh();
        await app.Pick(stick);
        await Ui.Until(() => page.Games.Count == 3 && page.Status.Kind != StatusKind.Busy);
        Assert.Equal((GamesTexts.DriveBack, true), (page.Status.Detail, page.Several.CanSave));
    });

    // "Their artwork" was said of one game.
    [Theory]
    [InlineData(1, "Its")]
    [InlineData(2, "Their")]
    public Task WhatStaysOfARemovedGameIsSaidOfOneOrOfSeveral(int removed, string whose) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Confirm = question =>
        {
            if (question.Title.StartsWith("Also delete", StringComparison.Ordinal))
            {
                ps2.HangUpOn = (BayWire.CommandFileList, ps2.Commands.Count(command => command == BayWire.CommandFileList) + 1);
            }

            return true;
        };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        page.SetSelection([.. page.Games.Take(removed)]);
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Games.Count == 3 - removed && page.Status.Kind == StatusKind.Warn);
        await app.Settled();
        Assert.StartsWith(whose + " artwork and OPL settings were not deleted. ", page.Status.Detail, StringComparison.Ordinal);
    });

    // Two sticks that changed letters meanwhile: the one with these games is plugged in still, at the other's letter.
    [Theory]
    [InlineData("change")]
    [InlineData("remove")]
    public Task TwoSticksThatChangedLettersGetNothing(string what) => Ui.Run(async () =>
    {
        var (stick, other) = (Stick(0x5A3C2E07), Stick(0x5A3C2E08));
        using var app = new TestApp(stick, other);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        var (before, others) = (Files(stick), Files(other));
        page.SetSelection([.. page.Games]);
        app.Confirm = _ =>
        {
            app.Drives.Now(stick with { Root = other.Root }, other with { Root = stick.Root });
            return true;
        };
        if (what == "change")
        {
            page.Several.CompatibilityModes[2].IsSet = true;
            page.Several.SaveCommand.Execute(null);
        }
        else
        {
            page.RemoveCommand.Execute(null);
        }

        await Ui.Until(() => !page.IsWorking && app.Questions.Count == 1);
        await app.Settled();
        Assert.Equal(before, Files(stick));
        Assert.Equal(others, Files(other));
    });

    // Where no game got a card for the same reason, that stands there, not that Logs has it.
    [Fact]
    public Task WhyNoGameGotACardStandsInTheNews() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Choose = _ => 0 };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        page.SetSelection([.. page.Games]);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        page.GiveCardsCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind == StatusKind.Warn);
        Assert.StartsWith("0 of ", page.Status.Headline, StringComparison.Ordinal);
        Assert.Equal("No card for: " + string.Join(", ", page.Games.Select(game => game.Title)) + ". OPL's partition is full.", page.Status.Detail);
    });

    // Its tooltip was the same on and off: that the game has a card already had to be guessed.
    [Fact]
    public Task GiveMemoryCardsSaysWhyItIsOff() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")] = "$VMC_0=SLUS_200.01_0\r\n"u8.ToArray();
        ps2.Files[(BayFolder.Vmc, "SLUS_200.01_0.bin")] = new byte[8 << 20];
        var drive = Stick(0x5A3C2E07);
        using var app = new TestApp(before => Ps2Tests.At(before, host), drive);
        var page = app.Main.Installed;
        Assert.Equal((false, GamesTexts.GiveCardsConnectFirst), (page.CanGiveCards, page.GiveCardsTip));
        await Ps2Tests.Connect(app);
        using var view = new PageView(page, app.Main);
        var button = view.Button("_Give memory cards…");
        Assert.True(ToolTipService.GetShowOnDisabled(button));
        Assert.Equal(GamesTexts.GiveCardsSelectFirst, button.ToolTip);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        Assert.Equal((false, "One has a memory card already."), (page.CanGiveCards, button.ToolTip));
        list.SelectAll();
        Assert.Equal((true, GamesTexts.GiveCardsTip), (page.CanGiveCards, button.ToolTip));

        // On a drive; a memory card device has a card for each game itself.
        await app.Pick(drive);
        var games = app.Main.DriveGames;
        await Ui.Until(() => games.Games.Count == 3);
        Assert.Equal(GamesTexts.GiveCardsSelectFirst, games.GiveCardsTip);
        games.SetSelection([.. games.Games]);
        Assert.Equal((true, GamesTexts.DriveGiveCardsTip), (games.CanGiveCards, games.GiveCardsTip));
        app.AskSetup = (_, setup) => setup with { Device = DriveDevice.Mmce };
        app.Main.Target.ChangeSetupCommand.Execute(null);
        await app.Settled();
        await Ui.Until(() => games.Games.Count == 3 && games.Status.Kind != StatusKind.Busy);
        games.SetSelection([.. games.Games]);
        Assert.Equal((false, GamesTexts.DeviceGivesCards), (games.CanGiveCards, games.GiveCardsTip));
    });

    // F2 and Ctrl+S were nowhere to be read; Ctrl+S did nothing with several games.
    [Fact]
    public Task TheKeysAreNamedAndSaveSeveralGamesToo() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games[0];
        await Ui.Until(() => page.CanEditSettings);
        view.LayOut();
        Assert.Equal(GamesTexts.TitleTip, view.Named<TextBox>("Title").ToolTip);
        Assert.Equal((GamesTexts.SaveTip, true), (view.Button("_Save changes").ToolTip, ToolTipService.GetShowOnDisabled(view.Button("_Save changes"))));
        Assert.Contains("F2", GamesTexts.TitleTip, StringComparison.Ordinal);
        Assert.Contains("F2", GamesTexts.DriveTitleTip, StringComparison.Ordinal);
        Assert.Contains("Ctrl+S", GamesTexts.SaveTip, StringComparison.Ordinal);
        Assert.Null(MainWindow.SaveOf(page));
        page.EditorTitle = "Uno";
        Assert.Same(page.SaveEditCommand, MainWindow.SaveOf(page));

        // In view, in place of the settings file's name, which is in the (i).
        Assert.Contains("Most games need no modes. Tick one only if a game doesn't start or stops.", view.Texts);
        Assert.Contains("(SLUS_200.01.cfg)", (string)view.All<InfoTip>().Single(tip => AutomationProperties.GetName(tip) == "More about game details").ToolTip, StringComparison.Ordinal);

        page.EditorTitle = "One";
        list.SelectAll();
        view.LayOut();
        Assert.Equal((GamesTexts.SaveTip, true), (view.Button("_Save changes").ToolTip, ToolTipService.GetShowOnDisabled(view.Button("_Save changes"))));
        Assert.Null(MainWindow.SaveOf(page));
        page.Several.CompatibilityModes[2].IsSet = true;
        Assert.Same(page.Several.SaveCommand, MainWindow.SaveOf(page));
    });

    // The boxes were gone from a screen reader's tree where it asked for the page before they were drawn, as on another page and back.
    [Fact]
    public Task TheModesStayInTheTreeOfAScreenReader() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        page.SetSelection([.. page.Games]);
        using var themes = new AppThemes();
        var panel = new SeveralGamesPanel { DataContext = page.Several };
        panel.ApplyTemplate();
        var modes = LogicalTreeHelper.GetChildren((DependencyObject)panel.Content).OfType<Grid>().Single().Children.OfType<ItemsControl>().Single(each => AutomationProperties.GetName(each) == "Modes");
        var peer = UIElementAutomationPeer.CreatePeerForElement(modes);
        Assert.Empty(Boxes(peer));
        panel.Measure(new Size(700, 176));
        panel.Arrange(new Rect(0, 0, 700, 176));
        panel.UpdateLayout();
        Assert.Equal(Enumerable.Range(1, 8).Select(mode => "Mode " + mode), Boxes(peer));
        Assert.Equal("Modes", peer.GetName());

        static IEnumerable<string> Boxes(AutomationPeer peer) =>
            (peer.GetChildren() ?? []).SelectMany(child => child.GetAutomationControlType() == AutomationControlType.CheckBox ? [child.GetName()] : Boxes(child));
    });

    // Eject and Change… beside the picker stayed as light as they are on.
    [Theory]
    [InlineData("LinkButton", "AppMuted")]
    [InlineData("AccentLink", "AppAccent")]
    public Task ALinkThatIsOffLooksOff(string style, string on) => Ui.Run(() =>
    {
        using var themes = new AppThemes();
        var link = new Button { Style = (Style)Application.Current.FindResource(style), Content = "Eject X:" };
        var page = new Grid { Children = { link } };
        void LayOut()
        {
            page.Measure(new Size(200, 40));
            page.Arrange(new Rect(0, 0, 200, 40));
            page.UpdateLayout();
        }

        LayOut();
        Assert.Equal(Application.Current.FindResource(on), link.Foreground);
        link.IsEnabled = false;
        LayOut();
        Assert.Equal(Application.Current.FindResource("AppDisabled"), PageView.Under<TextBlock>(link).Single().Foreground);
    });

    // A slim PS2 has no hard disk: its owner was sent to put Loadout Bay on a stick first. "Not connected" over the card said what the card says.
    [Fact]
    public Task TheFirstPageHasAWayForAPs2WithoutAHardDisk() => Ui.Run(async () =>
    {
        string off;
        using (Ps2Tests.Ps2(out off))
        {
        }

        using var app = new TestApp(before => before.BundledBay = [1, 2, 3]);
        var page = app.Main.Installed;
        using (var view = new PageView(page, app.Main))
        {
            Assert.Contains("No hard disk in your PS2, like a slim one? Plug a USB stick into this PC and pick it at GAMES ON.", view.Texts);
            Assert.DoesNotContain("Not connected", view.Texts);
            Assert.DoesNotContain(view.All<StatusPanel>(), panel => panel.IsVisible && panel.Status == page.Status);
        }

        // What a Connect says has its panel.
        app.Main.Settings.Host = off;
        Assert.False(page.ShowsStatus);
        page.ConnectCommand.Execute(null);
        await Ui.Until(() => !page.IsConnectRunning && page.Status.Kind == StatusKind.Error);
        Assert.True(page.ShowsStatus);
        using (var view = new PageView(page, app.Main))
        {
            Assert.Contains(page.Status.Headline, view.Texts);
        }

        // Whoever connected once has no such card.
        using var again = new TestApp(before => Ps2Tests.At(before, off));
        again.Main.Installed.EverConnected = true;
        Assert.Equal((true, string.Empty), (again.Main.Installed.ShowsStatus, again.Main.Installed.WithoutHardDisk));
    });

    // The free room stands in the picker, right under the header, and "Both" said nothing.
    [Fact]
    public Task ADrivesHeaderCountsItsGames() => Ui.Run(async () =>
    {
        var stick = Stick(0x5A3C2E08);
        using var app = new TestApp(stick);
        await app.Pick(stick);
        await Ui.Until(() => app.Main.DriveGames.Games.Count == 3);
        Assert.Equal("3 GAMES", app.Main.DriveGames.Summary);
        Assert.Contains(" free of ", app.Main.Target.Selected.Detail, StringComparison.OrdinalIgnoreCase);
        app.Main.DriveGames.Find.Text = "One";
        Assert.Equal("1 OF 3 GAMES", app.Main.DriveGames.Summary);
        Assert.Equal("OPL and NHDDL", DriveSetupText.Name(DriveLoader.Both));
    });

    // An image whose disc ID can't be read has no settings file: Ctrl+A leaves it out by itself.
    [Fact]
    public Task AGameWithoutADiscIdOnADriveIsLeftOutByItself() => Ui.Run(async () =>
    {
        var stick = Stick(0x5A3C2E09);
        await File.WriteAllBytesAsync(Path.Combine(stick.Root, "DVD", "Homebrew.iso"), new byte[40960]);
        using var app = new TestApp(stick) { Confirm = _ => true };
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 4);
        page.SetSelection([.. page.Games]);
        Assert.Equal(("4 games · Not for Homebrew.", "Homebrew\nLoadout can't read this game's disc ID, so it can't change it.", true), (page.GameLine, page.GameLineTip, page.Several.IsShown));
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Status.Kind != StatusKind.Busy);
        Assert.Equal((StatusKind.Ok, "Changed 3 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("Change 3 games?", app.Questions[^1].Title);
    });

    // The title is its file's name there too: what it becomes is said under it as it is typed.
    [Fact]
    public Task ATitleTypedOnADriveSaysWhatItBecomes() => Ui.Run(async () =>
    {
        var stick = Stick(0x5A3C2E0A);
        using var app = new TestApp(stick);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        page.SelectedGame = page.Games.Single(game => game.Title == "Two");
        page.SetSelection([page.SelectedGame]);
        Assert.Equal(GamesTexts.ModesNeeded, page.DetailsHelp);
        page.EditorTitle = "Two: The End?";
        Assert.Equal("On " + stick.Letter + " it becomes Two The End: a file's name can't hold : ?", page.DetailsHelp);
        page.SaveEditCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Status.Kind != StatusKind.Busy);
        Assert.Equal("Two The End", page.SelectedGame?.Title);
    });

    private static async Task ReadAgain(TestApp app, DriveGamesViewModel page, Action how)
    {
        var read = false;
        void Read(object? sender, EventArgs e) => read = true;
        page.GamesRead += Read;
        how();
        await Ui.Until(() => read && page.Status.Kind != StatusKind.Busy);
        page.GamesRead -= Read;
        await app.Settled();
    }

    private static List<(string Name, long Length)> Files(DriveTarget drive) =>
        [.. new DirectoryInfo(drive.Root).EnumerateFiles("*", SearchOption.AllDirectories).Select(file => (file.FullName, file.Length)).Order()];

    // Three games on a stick, the second with settings.
    private static DriveTarget Stick(uint serial)
    {
        var drive = TestApp.Drive("GAMES", serial);
        TestApp.GameOn(drive, "SLUS_200.01", "One");
        TestApp.GameOn(drive, "SLUS_200.02", "Two");
        TestApp.GameOn(drive, "SLUS_200.03", "Three");
        return drive;
    }

    private static FakeLoadoutBay Ps2(out string host)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        ps2.Games = [.. ps2.Games, ("PP.SLUS-20003.HDL.Three", BayGameTests.Synthetic("Three", "SLUS_200.03"))];
        return ps2;
    }
}
