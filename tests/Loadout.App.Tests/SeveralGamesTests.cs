using System.IO;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Library;

namespace Loadout.App;

/// <summary>GAME DETAILS with several games selected: their modes and transfer at once, on the PS2 and on a drive, as the page lays it out and as it is saved.</summary>
public sealed class SeveralGamesTests
{
    private const string One = "Title=One\r\n$Compatibility=33\r\n$DMA=2\r\n$VMC_0=SLUS_200.01_0\r\n";

    private const string Three = "$GSM=1\r\n$Compatibility=1\r\n";

    // What the list knows shows at once, nothing is read for it, and nothing moves as a second game is selected.
    [Fact]
    public Task TheyShowWhatTheyShareAndWhereTheyDiffer() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);
        view.LayOut();
        var places = Places(view, list);
        var reads = ps2.Commands.Count;

        list.SelectAll();
        view.LayOut();
        Assert.Equal(reads, ps2.Commands.Count);
        Assert.Equal(places, Places(view, list));
        Assert.Contains("GAME DETAILS", view.Texts);
        var heading = Assert.Single(view.All<TextBlock>(), text => text.Text == "3 games");
        Assert.Null(heading.ToolTip);
        Assert.Contains(view.All<InfoTip>(), tip => AutomationProperties.GetName(tip) == "More about game details");

        // Mode 1 in One and Three, mode 6 in One, the others in none; UDMA 4 but for One.
        Assert.Equal([null, false, false, false, false, null, false, false], Boxes(view).Select(box => box.IsChecked));
        Assert.Equal(("Mode 1. On in 2 of 3 games.", "Mode 2", "Mode 6. On in 1 of 3 games."), (Boxes(view)[0].ToolTip, Boxes(view)[1].ToolTip, Boxes(view)[5].ToolTip));
        Assert.Equal(["Mode 1", "Mode 2"], Boxes(view).Take(2).Select(AutomationProperties.GetName));
        var transfer = view.Named<ComboBox>("Transfer");
        Assert.Equal(-1, transfer.SelectedIndex);
        Assert.DoesNotContain("Mixed", transfer.Items.Cast<string>());
        var mixed = Assert.Single(view.All<TextBlock>(), text => text.Text == "Mixed");
        Assert.InRange(view.Place(mixed).Left, view.Place(transfer).Left + 8, view.Place(transfer).Left + 10);
        Assert.StartsWith("UDMA 4 in 2 of 3 games, MDMA 2 in 1.\n", (string)transfer.ToolTip, StringComparison.Ordinal);

        var title = view.Named<TextBox>("Title");
        var type = view.Named<ComboBox>("Disc type");
        Assert.Equal((false, string.Empty, false, -1), (title.IsEnabled, title.Text, type.IsEnabled, type.SelectedIndex));
        Assert.Equal((GamesTexts.SeveralTitlesTip, true), (title.ToolTip, ToolTipService.GetShowOnDisabled(title)));
        Assert.False(view.Button("_Save changes").IsEnabled);
        Assert.False(view.Button("_Undo changes").IsEnabled);
        Assert.Equal(["Modes", "Transfer", "_Undo changes", "_Save changes"], Stops(view));
        foreach (var said in new[] { GamesTexts.SeveralHelp, GamesTexts.StillHere })
        {
            var line = Assert.Single(view.All<TextBlock>(), text => text.Text == GamesTexts.SeveralHelp);
            var lines = TextProbe.Like(line).LinesOf(said, line.ActualWidth);
            Assert.True(lines <= 2, said + " takes " + lines + " lines");
        }
    });

    // WPF's own box goes from filled to clear at the first click.
    [Fact]
    public Task AClickTicksThenClearsAndUndoFillsItAgain() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var several = app.Main.Installed.Several;
        using var view = new PageView(app.Main.Installed, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        view.LayOut();
        var box = Boxes(view)[0];
        Assert.False(several.IsDirty);
        foreach (var on in (bool[])[true, false, true])
        {
            Click(box);
            Assert.Equal((on, on), (box.IsChecked, several.CompatibilityModes[0].IsSet));
            Assert.Equal(new SettingsChange(1, on ? (byte)1 : (byte)0, null), several.Change);
        }

        // A mode none of them has: ticked and cleared again it is no change.
        Click(Boxes(view)[2]);
        Assert.Equal(new SettingsChange(0b101, 0b101, null), several.Change);
        Click(Boxes(view)[2]);
        Assert.Equal(new SettingsChange(1, 1, null), several.Change);

        view.Named<ComboBox>("Transfer").SelectedIndex = 7;
        view.LayOut();
        Assert.Equal(new SettingsChange(1, 1, 7), several.Change);
        Assert.DoesNotContain("Mixed", view.Texts);
        Assert.True(view.Button("_Save changes").IsEnabled);

        view.Button("_Undo changes").Command.Execute(null);
        view.LayOut();
        Assert.Null(box.IsChecked);
        Assert.Contains("Mixed", view.Texts);
        Assert.False(view.Button("_Save changes").IsEnabled);
    });

    [Fact]
    public Task SavingAsksOnceAndChangesOnlyWhatWasTouched() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.CompatibilityModes[5].IsSet = false;

        // No: nothing, and the change stays.
        await Save(page);
        var question = Assert.Single(app.Questions, each => each.Title.StartsWith("Change", StringComparison.Ordinal));
        Assert.Equal(("Change 3 games?", "Mode 3 on, mode 6 off. Everything else stays as each game has it."), (question.Title, question.Body));
        Assert.Equal(("_Change 3 games", "_Cancel", false), (question.ConfirmLabel, question.CancelLabel, question.Destructive));
        Assert.Equal(["One", "Three", "Two"], question.Items!.Order());
        Assert.Equal((One, null, Three), Files(ps2));
        Assert.Equal(new SettingsChange(0b100100, 0b100, null), page.Several.Change);

        app.Confirm = _ => true;
        await Save(page);
        Assert.Equal((StatusKind.Ok, "Changed 3 games", "Mode 3 on, mode 6 off."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal((One.Replace("33", "5", StringComparison.Ordinal), "$Compatibility=4\r\n", Three.Replace("ity=1", "ity=5", StringComparison.Ordinal)), Files(ps2));

        // The list says so, the games stay selected, and the panel has what they have now.
        view.LayOut();
        Assert.Equal([("One", "1, 3", "MDMA 2"), ("Three", "1, 3", "UDMA 4"), ("Two", "3", "UDMA 4")], page.Games.Select(row => (row.Title, row.ModesLabel, row.TransferLabel)).Order());
        Assert.Equal(3, view.Named<ListView>("Installed games").SelectedItems.Count);
        Assert.Equal([null, false, true, false, false, false, false, false], Boxes(view).Select(box => box.IsChecked));
        Assert.False(page.Several.IsDirty);
        Assert.Contains(GamesTexts.SeveralHelp, view.Texts);
        Assert.Contains(app.Log.Recent, entry => entry.Contains("Saved the OPL settings of Two (SLUS_200.02.cfg): modes 3, transfer UDMA 4.", StringComparison.Ordinal));
    });

    // The PS2 is off in the middle: what was changed is said, the rest isn't, and the change waits in the panel, over the next Connect too.
    [Fact]
    public Task ALostConnectionKeepsTheChangeForOnceMore() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectAll();
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.Dma = 2;
        ps2.HangUpOn = (BayWire.CommandFileWrite, ps2.Commands.Count(command => command == BayWire.CommandFileWrite) + 2);
        await Save(page);
        Assert.Equal((StatusKind.Warn, "Changed 1 of 3 games", "The PS2 stopped answering. Connect again, then save once more."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        var first = ((InstalledGameRow)list.Items[0]).Title;
        Assert.Equal("One", first);
        Assert.Equal((One.Replace("33", "37", StringComparison.Ordinal), null, Three), Files(ps2));
        Assert.Equal("1, 3, 6", page.Games.Single(row => row.Title == "One").ModesLabel);
        view.LayOut();
        Assert.Equal(3, list.SelectedItems.Count);
        Assert.Contains(GamesTexts.StillHere, view.Texts);
        Assert.True(view.Button("_Save changes").IsEnabled);

        ps2.HangUpOn = null;
        await Ps2Tests.Connect(app);
        view.LayOut();
        Assert.Equal(3, list.SelectedItems.Count);
        Assert.Equal(new SettingsChange(0b100, 0b100, 2), page.Several.Change);
        Assert.Contains(GamesTexts.StillHere, view.Texts);

        await Save(page);
        Assert.Equal((StatusKind.Ok, "Changed 3 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal(
            (One.Replace("33", "37", StringComparison.Ordinal), "$Compatibility=4\r\n$DMA=2\r\n", Three.Replace("ity=1", "ity=5", StringComparison.Ordinal) + "$DMA=2\r\n"),
            Files(ps2));
    });

    // With the PS2 off nobody is asked about a change it can't be given, as with Remove…: the change stays, and once the PS2 is back it is asked about and made.
    [Fact]
    public Task ThePs2OffIsSaidBeforeTheQuestionAndTheChangeStays() => Ui.Run(async () =>
    {
        var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        ps2.Dispose();
        page.ConnectCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind == StatusKind.Error);
        using var view = new PageView(page, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        page.Several.CompatibilityModes[2].IsSet = true;
        var asked = app.Questions.Count;

        await Save(page);

        Assert.Equal(asked, app.Questions.Count);
        Assert.Equal((StatusKind.Error, GamesTexts.NoneChanged), (page.Status.Kind, page.Status.Headline));
        Assert.True(page.Several.IsDirty);

        // It answers again: the press alone finds that out.
        using var on = Ps2(out _, host);
        await Save(page);
        Assert.Equal(asked + 1, app.Questions.Count);
        Assert.Equal((StatusKind.Ok, "Changed 3 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("$Compatibility=4\r\n", Files(on).Two);
        page.SetSelection([page.Games[0]]);
        Assert.True(page.CanRemove);
    });

    // Another PS2 at the address has other games of these names: neither a save nor the change held reaches it.
    [Fact]
    public Task AnotherPs2GetsNothing() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, AskText = TestApp.AddsIt };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        page.Several.CompatibilityModes[2].IsSet = true;
        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        await Save(page);
        Assert.Equal(StatusKind.Warn, page.Status.Kind);
        Assert.StartsWith("Another PS2 answers at ", page.Status.Headline, StringComparison.Ordinal);
        Assert.True(page.Several.IsDirty);
        await Ps2Tests.Connect(app);
        Assert.False(page.Several.IsShown);
        Assert.False(page.Several.IsDirty);
        Assert.Equal((One, null, Three), Files(ps2));
    });

    [Fact]
    public Task AGameWhoseFileCantBeReadIsNamedAndTheOthersAreChanged() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.FailReads("Cfg/SLUS_200.03.cfg", 5);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        view.LayOut();
        Assert.Equal("Mode 6. On in 1 of 3 games. Not known for 1.", Boxes(view)[5].ToolTip);
        Assert.Contains("Mixed", view.Texts);
        page.Several.CompatibilityModes[2].IsSet = true;
        await Save(page);
        Assert.Equal((StatusKind.Warn, "Changed 2 of 3 games"), (page.Status.Kind, page.Status.Headline));
        SaysWhy(app, "Three", page.Status);
        Assert.Equal((One.Replace("33", "37", StringComparison.Ordinal), "$Compatibility=4\r\n", Three), Files(ps2));
        Assert.True(page.Several.CanSave);
        Assert.Equal(string.Empty, page.Games.Single(row => row.Title == "Three").ModesLabel);
    });

    // OPL reads the settings of a game whose header keeps the ";1" from a file Loadout doesn't write.
    [Fact]
    public Task AGameWithItsSettingsElsewhereIsLeftOutAndNamed() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Games = [.. ps2.Games.Take(2), ("PP.SLUS-20003.HDL.Three", BayGameTests.Synthetic("Three", "SLUS_200.03;1"))];
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectAll();
        view.LayOut();
        var heading = Assert.Single(view.All<TextBlock>(), text => text.Text == "3 games · Not for Three.");
        Assert.Equal("Three\n" + OplGameSettings.OtherFile, heading.ToolTip);
        page.Several.CompatibilityModes[2].IsSet = true;
        await Save(page);
        Assert.Equal(("Change 2 games?", "Mode 3 on. Everything else stays as each game has it. Not for Three."), (app.Questions[^1].Title, app.Questions[^1].Body));
        Assert.Equal("Changed 2 games", page.Status.Headline);
        Assert.Equal(Three, Files(ps2).Three);
        Assert.Equal(3, list.SelectedItems.Count);
    });

    // An incomplete install among them, as Ctrl+A takes it, is left out by itself; the heading and the question say so.
    [Fact]
    public Task AnUnfinishedInstallAmongThemIsLeftOutByItself() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Games = [("PP.SLUS-20001.HDL.One", new byte[1024]), .. ps2.Games.Skip(1)];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        var place = view.Place(list);
        list.SelectAll();
        view.LayOut();
        Assert.Equal(place, view.Place(list));
        var unfinished = page.Games.Single(game => game.Incomplete).Title;
        var heading = Assert.Single(view.All<TextBlock>(), text => text.Text == "3 games · Not for " + unfinished + ".");
        Assert.Equal(unfinished + "\nAn incomplete install can't be changed. Installing the game again replaces it.", heading.ToolTip);
        Assert.Equal([true, false], page.Several.CompatibilityModes.Take(2).Select(mode => mode.Tip.Contains("1 of 2 games", StringComparison.Ordinal)));
        page.Several.CompatibilityModes[2].IsSet = true;
        app.Confirm = _ => true;
        await Save(page);
        Assert.Equal(
            ("Change 2 games?", "Mode 3 on. Everything else stays as each game has it. Not for " + unfinished + ": its install is incomplete."),
            (app.Questions[^1].Title, app.Questions[^1].Body));
        Assert.Equal((StatusKind.Ok, "Changed 2 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal((One, "$Compatibility=4\r\n", "$GSM=1\r\n$Compatibility=5\r\n"), Files(ps2));
        Assert.Equal(3, list.SelectedItems.Count);

        // Nothing but unfinished ones: why, in the fields' place.
        ps2.Games = [.. ps2.Games.Select(game => (game.Item1, new byte[1024]))];
        await Ps2Tests.Connect(app);
        list.SelectAll();
        view.LayOut();
        Assert.False(page.Several.IsShown);
        Assert.Contains("Incomplete installs can't be changed. Installing the games again replaces them.", view.Texts);
        Assert.Contains("–", PageView.Under<TextBlock>(list).Select(text => text.Text));
        Assert.DoesNotContain("0x00", view.Texts);
    });

    // One more game by Ctrl and a click keeps what was ticked; other games begin anew.
    [Fact]
    public Task ATickStaysWhileTheSelectionGrows() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Games = [.. ps2.Games, ("PP.SLUS-20004.HDL.Four", BayGameTests.Synthetic("Four", "SLUS_200.04"))];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        InstalledGameRow Row(string title) => page.Games.Single(game => game.Title == title);
        list.SelectedItems.Add(Row("One"));
        Assert.False(page.Several.IsShown);
        list.SelectedItems.Add(Row("Two"));
        page.Several.CompatibilityModes[2].IsSet = true;
        list.SelectedItems.Add(Row("Three"));
        Assert.Equal(new SettingsChange(4, 4, null), page.Several.Change);
        Assert.Equal("3 games", page.GameLine);
        list.SelectedItems.Remove(Row("Two"));
        Assert.Equal(new SettingsChange(4, 4, null), page.Several.Change);
        Assert.Equal(GamesTexts.SeveralHelp, page.Several.Help);

        // Find a game hides neither of the two while their change isn't saved.
        page.Find.Text = "four";
        Assert.Equal(["Four", "One", "Three"], list.Items.Cast<InstalledGameRow>().Select(game => game.Title).Order());
        Assert.Equal((2, new SettingsChange(4, 4, null)), (list.SelectedItems.Count, page.Several.Change));
        page.Find.Clear();

        list.SelectedItem = Row("Four");
        Assert.True(page.CanEdit);
        list.SelectedItems.Add(Row("Two"));
        Assert.False(page.Several.IsDirty);
    });

    // On a drive the modes alone, read with its list; and nothing on one for NHDDL alone.
    [Fact]
    public Task OnADriveTheModesAlone() => Ui.Run(async () =>
    {
        var drive = TestApp.Drive("GAMES", 0x5A3C1E17);
        TestApp.GameOn(drive, "SLUS_200.01", "One");
        TestApp.GameOn(drive, "SLUS_200.02", "Two");
        var cfg = Directory.CreateDirectory(Path.Combine(drive.Root, "CFG")).FullName;
        await File.WriteAllTextAsync(Path.Combine(cfg, "SLUS_200.01.cfg"), One);
        using var app = new TestApp(drive) { Confirm = _ => true };
        await app.Pick(drive);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 2);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        view.LayOut();
        var places = Places(view, list);
        list.SelectAll();
        view.LayOut();
        Assert.Equal(places, Places(view, list));
        Assert.Contains("2 games", view.Texts);
        Assert.Equal([null, false, false, false, false, null, false, false], Boxes(view).Select(box => box.IsChecked));
        Assert.DoesNotContain(view.All<ComboBox>(), box => AutomationProperties.GetName(box) is "Transfer" or "Disc type");
        Assert.DoesNotContain("Mixed", view.Texts);
        Assert.Equal(GamesTexts.SeveralDriveTitlesTip, view.Named<TextBox>("Title").ToolTip);
        Assert.Equal(["Modes", "_Undo changes", "_Save changes"], Stops(view));

        Click(Boxes(view)[5]);
        await Save(page);
        Assert.Equal(("Change 2 games?", "Mode 6 on. Everything else stays as each game has it."), (app.Questions[^1].Title, app.Questions[^1].Body));
        Assert.Equal((StatusKind.Ok, "Changed 2 games", "Mode 6 on."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal((One, "$Compatibility=32\r\n"), (await File.ReadAllTextAsync(Path.Combine(cfg, "SLUS_200.01.cfg")), await File.ReadAllTextAsync(Path.Combine(cfg, "SLUS_200.02.cfg"))));
        Assert.Equal(2, list.SelectedItems.Count);
        Assert.Equal([null, false, false, false, false, true, false, false], page.Several.CompatibilityModes.Select(mode => mode.IsSet));

        // One another program holds is named, and the change stays.
        Click(Boxes(view)[2]);
        using (new FileStream(Path.Combine(cfg, "SLUS_200.02.cfg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Save(page);
        }

        Assert.Equal("Changed 1 of 2 games", page.Status.Headline);
        SaysWhy(app, "Two", page.Status);
        Assert.True(page.Several.CanSave);
        Assert.Equal(GamesTexts.StillHere, page.Several.Help);
    });

    [Fact]
    public Task ADriveForNhddlAloneHasNoModes() => Ui.Run(async () =>
    {
        var drive = TestApp.Drive("NHDDL", 0x5A3C1E18);
        TestApp.GameOn(drive, "SLUS_200.01", "One");
        TestApp.GameOn(drive, "SLUS_200.02", "Two");
        using var app = new TestApp(drive);
        await app.Pick(drive, DriveLoader.Nhddl);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 2);
        using var view = new PageView(page, app.Main);
        view.Named<ListView>("Installed games").SelectAll();
        view.LayOut();
        Assert.False(page.Several.IsShown);
        Assert.Contains("Select one game to change its title. Remove… and Give memory cards… act on all the selected games.", view.Texts);
    });

    // New settings files take room, so the picker may say another "GB free" after the save and have the list read again: the news stays, the games stay
    // selected, and what wasn't saved waits. Only the next read has the list's own line.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhereADrivesFreeRoomIsAnotherTheNewsStays(bool oneFails) => Ui.Run(async () =>
    {
        var drive = Stick(0x5A3C1E19);
        using var app = new TestApp(drive);
        await app.Pick(drive);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        Select(list, "One", "Two");
        page.Several.CompatibilityModes[2].IsSet = true;
        app.Confirm = _ =>
        {
            app.Drives.Now(drive with { FreeBytes = drive.FreeBytes - (12L << 20) });
            return true;
        };
        var reads = 0;
        page.GamesRead += (_, _) => reads++;
        using (oneFails ? new FileStream(Path.Combine(drive.Root, "CFG", "SLUS_200.02.cfg"), FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            await Save(page);
            await Ui.Until(() => reads == 1 && page.Status.Kind != StatusKind.Busy);
        }

        view.LayOut();
        Assert.Equal(oneFails ? (StatusKind.Warn, "Changed 1 of 2 games") : (StatusKind.Ok, "Changed 2 games"), (page.Status.Kind, page.Status.Headline));
        if (oneFails)
        {
            SaysWhy(app, "Two", page.Status);
        }
        else
        {
            Assert.Equal("Mode 3 on.", page.Status.Detail);
        }

        Assert.Equal(["One", "Two"], Titles(list));
        Assert.Equal((oneFails ? new SettingsChange(4, 4, null) : SettingsChange.None, oneFails ? GamesTexts.StillHere : GamesTexts.SeveralHelp), (page.Several.Change, page.Several.Help));

        page.ReadCommand.Execute(null);
        await Ui.Until(() => reads == 2 && page.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Read ", page.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(["One", "Two"], Titles(list));
        Assert.Equal(oneFails, page.Several.IsDirty);
    });

    // Other games clicked while it saves: what wasn't saved for all stays with its own games, never with those.
    [Fact]
    public Task AChangeThatWaitsStaysWithItsOwnGames() => Ui.Run(async () =>
    {
        var drive = Stick(0x5A3C1E23);
        using var app = new TestApp(drive) { Confirm = _ => true };
        await app.Pick(drive);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        Select(list, "One", "Two");
        page.Several.CompatibilityModes[2].IsSet = true;
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(page.IsWorking) && page.IsWorking)
            {
                Select(list, "One", "Three");
            }
        };
        using (new FileStream(Path.Combine(drive.Root, "CFG", "SLUS_200.02.cfg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Save(page);
        }

        Assert.Equal("Changed 1 of 2 games", page.Status.Headline);
        SaysWhy(app, "Two", page.Status);
        Assert.Equal(["One", "Two"], Titles(list));
        Assert.Equal((new SettingsChange(4, 4, null), GamesTexts.StillHere), (page.Several.Change, page.Several.Help));
        Assert.Equal("Mode 3. On in 1 of 2 games.", page.Several.CompatibilityModes[2].Tip);
    });

    // The stick pulled out while it saves, and back, as another letter too: its page says how the save went, with the games and the change to save once
    // more. The PS2 or another stick looked at meanwhile has none of it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AStickPulledOutWhileItSavesHasTheChangeWhenItIsBack(bool anotherMeanwhile) => Ui.Run(async () =>
    {
        var (stick, other) = (Stick(0x5A3C1E20), Stick(0x5A3C1E21));
        using var app = new TestApp(stick, other);
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 3);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        Select(list, "One", "Two");
        page.Several.CompatibilityModes[2].IsSet = true;
        var back = stick with { Root = stick.Root.TrimEnd('\\') + "-back\\" };
        app.Confirm = _ =>
        {
            Directory.Move(stick.Root, back.Root);
            app.Drives.Now(other);
            return true;
        };
        await Save(page);
        Assert.Same(app.Main.Installed, app.Main.Pages[0].Content);
        Assert.Contains(app.Log.Recent, line => line.Contains("No game was changed. ", StringComparison.Ordinal));

        if (anotherMeanwhile)
        {
            await app.Pick(other);
            await Ui.Until(() => page.Games.Count == 3 && page.Status.Kind != StatusKind.Busy);
            Assert.StartsWith("Read ", page.Status.Headline, StringComparison.Ordinal);
            Assert.Equal((false, false, 0), (page.Several.IsDirty, page.NamesGame, list.SelectedItems.Count));
        }

        app.Drives.Now(other, back);
        if (anotherMeanwhile)
        {
            await app.Pick(back);
        }
        else
        {
            app.Main.Target.Refresh();
        }

        await Ui.Until(() => app.Main.Target.Drive == back && page.Games.Count == 3 && page.Status.Kind != StatusKind.Busy);
        view.LayOut();
        Assert.Same(page, app.Main.Pages[0].Content);
        Assert.Equal((StatusKind.Warn, "No game was changed", GamesTexts.DriveBack), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(["One", "Two"], Titles(list));
        Assert.Equal((new SettingsChange(4, 4, null), GamesTexts.StillHere, true), (page.Several.Change, page.Several.Help, page.Several.CanSave));

        app.Confirm = _ => true;
        await Save(page);
        Assert.Equal((StatusKind.Ok, "Changed 2 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("$VMC_0=x\r\n$Compatibility=4\r\n", await File.ReadAllTextAsync(Path.Combine(back.Root, "CFG", "SLUS_200.02.cfg")));
        Assert.False(Directory.Exists(stick.Root));
        page.ReadCommand.Execute(null);
        await Ui.Until(() => page.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Read ", page.Status.Headline, StringComparison.Ordinal);
    });

    // Settings or another page looked at, and back: the list is made anew, and the games are selected again with what wasn't saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnotherPageAndBackKeepsThemAndTheirChange(bool ticked) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        var drive = Stick(0x5A3C1E22);
        using var app = new TestApp(before => Ps2Tests.At(before, host), drive);
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        var change = ticked ? new SettingsChange(4, 4, 2) : SettingsChange.None;
        using (var view = new PageView(page, app.Main))
        {
            Select(view.Named<ListView>("Installed games"), "One", "Three");
            page.Several.CompatibilityModes[2].IsSet = ticked ? true : page.Several.CompatibilityModes[2].IsSet;
            page.Several.Dma = ticked ? 2 : page.Several.Dma;
            Assert.Equal(change, page.Several.Change);
        }

        using (var view = new PageView(page, app.Main))
        {
            view.LayOut();
            Assert.Equal(["One", "Three"], Titles(view.Named<ListView>("Installed games")));
            Assert.Equal(("2 games", change), (page.GameLine, page.Several.Change));
        }

        await app.Pick(drive);
        var onDrive = app.Main.DriveGames;
        await Ui.Until(() => onDrive.Games.Count == 3);
        change = change with { Dma = null };
        using (var view = new PageView(onDrive, app.Main))
        {
            Select(view.Named<ListView>("Installed games"), "One", "Three");
            onDrive.Several.CompatibilityModes[2].IsSet = ticked ? true : onDrive.Several.CompatibilityModes[2].IsSet;
        }

        using (var view = new PageView(onDrive, app.Main))
        {
            view.LayOut();
            Assert.Equal(["One", "Three"], Titles(view.Named<ListView>("Installed games")));
            Assert.Equal(("2 games", change), (onDrive.GameLine, onDrive.Several.Change));
        }
    });

    // As the rail does it, in the one window: the old page's list loses its row selected, then its games, as its page goes, and that is nobody's click.
    [Theory]
    [InlineData(false, "Logs")]
    [InlineData(true, "Logs")]
    [InlineData(true, "Artwork")]
    [InlineData(true, "About")]
    public Task TheRailToAnotherPageAndBackKeepsThem(bool onDrive, string other) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        var drive = Stick(0x5A3C1E22);
        using var app = new TestApp(before => Ps2Tests.At(before, host), drive);
        await Ps2Tests.Connect(app);
        if (onDrive)
        {
            await app.Pick(drive);
            await Ui.Until(() => app.Main.DriveGames.Games.Count == 3);
        }

        object page = onDrive ? app.Main.DriveGames : app.Main.Installed;
        using var view = new PageView(page, app.Main);
        Select(view.Named<ListView>("Installed games"), "One", "Three");
        string Line() => onDrive ? app.Main.DriveGames.GameLine : app.Main.Installed.GameLine;
        Assert.Equal("2 games", Line());

        view.Show(app.Main.Pages.Single(each => each.Title == other).Content);
        await Ui.Idle();
        Assert.Equal("2 games", Line());
        view.Show(page);
        await Ui.Idle();

        Assert.Equal(["One", "Three"], Titles(view.Named<ListView>("Installed games")));
        Assert.Equal("2 games", Line());
    });

    // A picture of one's own chosen on the Artwork page for one of them gives its row another cover: they stay together all the same, with what wasn't saved.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnOwnCoverForOneOfThemKeepsThemAndTheirChange(bool onDrive) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        var drive = Stick(0x5A3C1E23);
        using var app = new TestApp(before => Ps2Tests.At(before, host), drive);
        await Ps2Tests.Connect(app);
        if (onDrive)
        {
            await app.Pick(drive);
            await Ui.Until(() => app.Main.DriveGames.Games.Count == 3);
        }

        object page = onDrive ? app.Main.DriveGames : app.Main.Installed;
        var several = onDrive ? app.Main.DriveGames.Several : app.Main.Installed.Several;
        using (var view = new PageView(page, app.Main))
        {
            Select(view.Named<ListView>("Installed games"), "One", "Three");
            several.CompatibilityModes[2].IsSet = true;
        }

        var artwork = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == artwork);
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        artwork.ShowPicture = OwnPicturePageTests.Uses(app, Loadout.Artwork.OplArtKind.Cover);
        await artwork.ChangePictureAsync(OwnPicturePageTests.Row(artwork, 1), null);
        Assert.True(artwork.Status.Kind == StatusKind.Ok, artwork.Status.Headline + ": " + artwork.Status.Detail);

        using (var view = new PageView(page, app.Main))
        {
            view.LayOut();
            Assert.Equal(["One", "Three"], Titles(view.Named<ListView>("Installed games")));
            Assert.Equal((true, new SettingsChange(4, 4, null)), (several.IsShown, several.Change));
        }

        Assert.NotNull(onDrive ? app.Main.DriveGames.Games.Single(game => game.Title == "One").ArtPath : app.Main.Installed.Games.Single(game => game.Title == "One").ArtPath);
    });

    // A title typed for one game, and a mode, not saved: they wait while several are changed, also where that changes nothing of this game's (mode 1).
    [Theory]
    [InlineData(2, new[] { true, true, true, false, false, true, false, false })]
    [InlineData(0, new[] { true, true, false, false, false, true, false, false })]
    public Task WhatWasTypedForOneGameOutlivesASaveOfSeveral(int mode, bool[] modes) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);
        page.EditorTitle = "My title";
        page.CompatibilityModes[1].IsSet = true;
        list.SelectedItems.Add(page.Games.Single(game => game.Title == "Two"));
        page.Several.CompatibilityModes[mode].IsSet = true;
        await Save(page);
        Assert.Equal("Changed 2 games", page.Status.Headline);

        // One alone again: by a click on it once its settings are read, or as another page's list does it.
        await Ui.Until(() => !page.IsReadingSettings);
        if (mode == 2)
        {
            list.SelectedItems.Remove(page.Games.Single(game => game.Title == "Two"));
        }
        else
        {
            Select(list, "One");
        }

        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);
        Assert.Equal(("My title", true), (page.EditorTitle, page.IsDirty));
        Assert.Equal(modes, page.CompatibilityModes.Select(each => each.IsSet));

        // Another game alone drops it, as it always did.
        list.SelectedItem = page.Games.Single(game => game.Title == "Two");
        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);
        Assert.False(page.IsDirty);
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);
        Assert.Equal(("One", false), (page.EditorTitle, page.IsDirty));
    });

    // A saved list knows neither the modes nor under which name OPL keeps a game's settings: several games wait for a Connect, and one game's header says it.
    [Fact]
    public Task ASavedListOffersNoFileThatOplNeverOpens() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Games = [.. ps2.Games.Take(2), ("PP.SLUS-20003.HDL.Three", BayGameTests.Synthetic("Three", "SLUS_200.03;1"))];
        ps2.Files.Remove((BayFolder.Cfg, "SLUS_200.03.cfg"));
        Loadout.Persistence.SavedInstalledGames? saved;
        using (var first = new TestApp(before => Ps2Tests.At(before, host)))
        {
            await Ps2Tests.Connect(first);
            saved = first.SavedList.Load();
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        var page = app.Main.Installed;
        page.ShowSavedList(saved!);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectAll();
        view.LayOut();
        Assert.False(page.Several.IsShown);
        Assert.Contains(GamesTexts.SeveralConnectFirst, view.Texts);

        list.SelectedItem = page.Games.Single(game => game.Title == "Three");
        await Ui.Until(() => !page.IsReadingSettings);
        Assert.Equal((false, OplGameSettings.OtherFile, true), (page.CanEditSettings, page.DetailsHelp, page.DetailsHelpIsError));
        list.SelectedItem = page.Games.Single(game => game.Title == "One");
        await Ui.Until(() => page.CanEditSettings && !page.IsReadingSettings);

        await Ps2Tests.Connect(app);
        list.SelectAll();
        Assert.True(page.Several.IsShown);
        Assert.Equal("3 games · Not for Three.", page.GameLine);
    });

    // A game there twice, whose copies OPL opens two files for: a change of one of them says nothing of the two rows' modes.
    [Fact]
    public Task AGameThereTwiceWithTwoFilesShowsNoModesAfterASave() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        ps2.Games = [.. ps2.Games, ("PP.SLUS-20001.HDL.Again", BayGameTests.Synthetic("Again", "SLUS_200.01;1"))];
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        Select(view.Named<ListView>("Installed games"), "One", "Two");
        page.Several.CompatibilityModes[2].IsSet = true;
        await Save(page);
        Assert.Equal("Changed 2 games", page.Status.Headline);
        Assert.Equal([("Again", ""), ("One", ""), ("Three", "1"), ("Two", "3")], page.Games.Select(row => (row.Title, row.ModesLabel)).Order());
        Assert.False(page.Several.IsDirty);
    });

    // A power cut left One's settings only as their .part: the Connect that gives them their name back shows them, and several games selected stay so.
    [Fact]
    public Task AConnectThatPutsSettingsBackShowsThem() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectAll();
        page.Several.CompatibilityModes[2].IsSet = true;

        // The automatic backup that the first Connect began reads the PS2's files still: they change once it is over.
        await Ui.Until(() => app.Main.UpdateWaits() is null && app.Main.BayTurn.Holder is null);
        ps2.Files.Remove((BayFolder.Cfg, "SLUS_200.01.cfg"));
        ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg.part")] = Encoding.ASCII.GetBytes(One);
        await Ps2Tests.Connect(app);
        Assert.Equal(One, Files(ps2).One);
        var row = page.Games.Single(game => game.Title == "One");
        Assert.Equal(("1, 6", "MDMA 2", "SLUS_200.01_0"), (row.ModesLabel, row.TransferLabel, row.MemoryCard?.Card));
        Assert.Equal((3, new SettingsChange(4, 4, null)), (list.SelectedItems.Count, page.Several.Change));
        Assert.Equal("Mode 6. On in 1 of 3 games.", page.Several.CompatibilityModes[5].Tip);
    });

    // Another drive picked while it saves shows its own list and status: how far the save is, and what came of it, are the first one's.
    [Fact]
    public Task AnotherDrivePickedWhileItSavesSaysNothingOfIt() => Ui.Run(async () =>
    {
        const int Count = 250;
        var (stick, other) = (Stick(0x5A3C1E30), Stick(0x5A3C1E31));
        for (var game = 4; game <= Count; game++)
        {
            TestApp.GameOn(stick, $"SLUS_21{game / 100}.{game % 100:00}", "Game " + game);
        }

        using var app = new TestApp(stick, other) { Confirm = _ => true };
        await app.Pick(stick);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == Count && page.Status.Kind != StatusKind.Busy);
        page.SetSelection([.. page.Games]);
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.SaveCommand.Execute(null);
        app.Main.Target.Pick(other.Key);
        Assert.True(page.IsWorking);
        await Ui.Until(() => !page.IsWorking && page.Games.Count == 3);
        await Ui.Idle();
        await Ui.Until(() => page.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Read ", page.Status.Headline, StringComparison.Ordinal);
        Assert.Contains(app.Log.Recent, line => line.StartsWith("Changed ", StringComparison.Ordinal));
    });

    // Installed Games read again by itself, as after a change of the disk: the several stay selected, also without a change of theirs, or with one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AReadNobodyPressedKeepsThemSelected(bool ticked) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        Select(list, "Two", "Three");
        page.Several.CompatibilityModes[2].IsSet = ticked ? true : page.Several.CompatibilityModes[2].IsSet;
        page.ReadAgainCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        await Ui.Idle();
        Assert.Equal(["Three", "Two"], Titles(list));
        Assert.Equal((true, ticked, "2 games"), (page.Several.IsShown, page.Several.IsDirty, page.GameLine));
    });

    // The one game that wasn't changed has its reason in the news, as Logs has it: a line there ends where a very long path would.
    private static void SaysWhy(TestApp app, string title, PageStatus news)
    {
        var line = app.Log.Recent.Last(each => each.Contains(" was not changed", StringComparison.Ordinal));
        var why = line[(line.IndexOf(" was not changed", StringComparison.Ordinal) + " was not changed".Length)..].TrimStart('.', ':', ' ').TrimEnd('.', '\u2026');
        Assert.NotEmpty(why);
        Assert.StartsWith("Not changed: " + title + ". " + char.ToUpperInvariant(why[0]) + why[1..], news.Detail, StringComparison.Ordinal);
        Assert.Matches(@"[^.]\.$", news.Detail);
    }

    // Three games on a stick, the second with settings.
    private static DriveTarget Stick(uint serial)
    {
        var drive = TestApp.Drive("GAMES", serial);
        TestApp.GameOn(drive, "SLUS_200.01", "One");
        TestApp.GameOn(drive, "SLUS_200.02", "Two");
        TestApp.GameOn(drive, "SLUS_200.03", "Three");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(drive.Root, "CFG")).FullName, "SLUS_200.02.cfg"), "$VMC_0=x\r\n");
        return drive;
    }

    // As a person does it, with Ctrl and a click.
    private static void Select(ListView list, params string[] titles)
    {
        list.SelectedItems.Clear();
        foreach (var title in titles)
        {
            list.SelectedItems.Add(list.Items.Cast<object>().Single(row => TitleOf(row) == title));
        }
    }

    private static string[] Titles(ListView list) => [.. list.SelectedItems.Cast<object>().Select(TitleOf).Order()];

    private static string TitleOf(object row) => row is DriveGame game ? game.Title : ((InstalledGameRow)row).Title;

    private static FakeLoadoutBay Ps2(out string host, string? again = null)
    {
        var ps2 = Ps2Tests.Ps2(out host, again);
        ps2.Games = [.. ps2.Games, ("PP.SLUS-20003.HDL.Three", BayGameTests.Synthetic("Three", "SLUS_200.03"))];
        ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")] = Encoding.ASCII.GetBytes(One);
        ps2.Files[(BayFolder.Cfg, "SLUS_200.03.cfg")] = Encoding.ASCII.GetBytes(Three);
        return ps2;
    }

    private static (string? One, string? Two, string? Three) Files(FakeLoadoutBay ps2)
    {
        string? File(int game) => ps2.Files.TryGetValue((BayFolder.Cfg, $"SLUS_200.0{game}.cfg"), out var content) ? Encoding.ASCII.GetString(content) : null;
        return (File(1), File(2), File(3));
    }

    private static async Task Save(InstalledGamesViewModel page)
    {
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind != StatusKind.Busy);
        await Ui.Idle();
    }

    private static async Task Save(DriveGamesViewModel page)
    {
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Status.Kind != StatusKind.Busy);
        await Ui.Idle();
    }

    private static List<CheckBox> Boxes(PageView view) => [.. PageView.Under<CheckBox>(view.Named<ItemsControl>("Modes"))];

    // As a mouse, a key or a screen reader does it.
    private static void Click(CheckBox box) => ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();

    // The list and each field, which stand where they stand for one game.
    private static List<System.Windows.Rect> Places(PageView view, ListView list) =>
        [view.Place(list), view.Place(view.Named<TextBox>("Title")), .. Boxes(view).Select(view.Place), view.Place(view.Button("_Save changes")),
            .. view.All<ComboBox>().Where(box => AutomationProperties.GetName(box) is "Transfer" or "Disc type").Select(view.Place)];

    // By the order of Tab, what is on or can be.
    private static List<string> Stops(PageView view)
    {
        var modes = view.Named<ItemsControl>("Modes");
        var panel = Assert.Single(view.All<DockPanel>(), each => KeyboardNavigation.GetTabNavigation(each) == KeyboardNavigationMode.Local && each.IsAncestorOf(modes));
        return [.. PageView.Under<System.Windows.FrameworkElement>(panel)
            .Where(each => KeyboardNavigation.GetTabIndex(each) != int.MaxValue)
            .OrderBy(KeyboardNavigation.GetTabIndex)
            .Select(each => AutomationProperties.GetName(each) is { Length: > 0 } name ? name : (string)((Button)each).Content)];
    }
}
