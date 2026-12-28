using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Fakes;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// What Back up discs says of a disc stays until the person has done something about it: a copy that doesn't match, or isn't checked, isn't made
/// to look perfect by the compressing after it, nor lost behind the next disc; and an install from there that failed is the page's news.
/// </summary>
public sealed class DiscNewsTests
{
    private const int Sectors = 1200;

    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);

    // With the page as somebody gets it, DVDs as CHD: "Compressed …" in green stood there in the amber news' place after every bad copy.
    [Theory]
    [InlineData(null, "Backed up Game SLUS-20001; not checked yet", StatusKind.Warn)]
    [InlineData(false, "Backed up Game SLUS-20001, but it doesn't match Redump", StatusKind.Warn)]
    [InlineData(true, "Backed up Game 0", StatusKind.Ok)]
    public Task TheCompressingKeepsWhatTheBackupSaid(bool? matches, string headline, StatusKind kind) => Ui.Run(async () =>
    {
        using var app = App();
        if (matches is { } good)
        {
            app.RedumpLists(TestApp.Disc(good ? "SLUS_200.01" : "SLUS_200.02", Sectors));
        }

        var page = app.Main.Backup;
        var said = new List<string>();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(page.Status))
            {
                said.Add(page.Status.Headline);
            }
        };
        await BackUp(app);
        Assert.Equal("CHD", Assert.Single(page.Backups).FormatLabel);
        Assert.Equal((kind, headline), (page.Status.Kind, page.Status.Headline));
        Assert.Matches(@" Kept as a CHD, 9\d% smaller\.$", page.Status.Detail);
        Assert.Contains(kind == StatusKind.Ok ? "It matches Redump: the copy is exact." : matches is null ? "The copy is checked when Loadout next gets the list." : "Back up again: two equal copies mean another printing.", page.Status.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(said, each => each.StartsWith("Compressed", StringComparison.Ordinal));
        Assert.Contains(app.Log.Recent, line => line.Contains("Compressed Game", StringComparison.Ordinal));
    });

    // Nor does a compressing that couldn't be done take it away: why is added.
    [Fact]
    public Task ACompressingThatCantBeDoneIsAddedToo() => Ui.Run(async () =>
    {
        using var app = App();
        NoChdFor(app, "SLUS_200.01");
        await BackUp(app);
        var status = app.Main.Backup.Status;
        Assert.Equal("ISO", Assert.Single(app.Main.Backup.Backups).FormatLabel);
        Assert.Equal((StatusKind.Warn, "Backed up Game SLUS-20001; not checked yet"), (status.Kind, status.Headline));
        Assert.Contains("The copy is checked when Loadout next gets the list. It could not be compressed", status.Detail, StringComparison.Ordinal);
    });

    // Keep going: the finished disc comes out, the drive is empty, the next disc is read and ends well, another page and back. The first one's
    // warning is there all the time, and goes only once the person did something in the list, with the next news.
    [Fact]
    public Task AWarningStaysBesideTheNextDiscs() => Ui.Run(async () =>
    {
        using var app = App();
        app.RedumpLists(TestApp.Disc("SLUS_200.02", Sectors));
        var page = app.Main.Backup;
        page.KeepGoing = true;
        using var view = new PageView(page, app.Main);
        await PutIn(app, "SLUS_200.01");
        const string Bad = "Backed up Game SLUS-20001, but it doesn't match Redump";
        const string Line = "Earlier: Game SLUS-20001 doesn't match Redump";
        Assert.Equal(Bad, page.Status.Headline);
        await Compressed(app);
        Assert.EndsWith("% smaller. Insert the next disc.", page.Status.Detail, StringComparison.Ordinal);
        Fits(app);

        app.Discs.Put(null);
        await BackupTests.Look(app);
        Assert.Equal((StatusKind.Warn, Bad), (page.Status.Kind, page.Status.Headline));
        view.LayOut();
        Assert.DoesNotContain(view.Texts, text => text.StartsWith("Earlier", StringComparison.Ordinal));

        using (var hold = BackupTests.Hold(app))
        {
            app.Discs.Put(TestApp.Disc("SLUS_200.02", Sectors));
            var reads = Look(app);
            await Ui.Until(() => hold.IsHeld);
            view.LayOut();
            Assert.Equal("Backing up Game SLUS-20002", page.Status.Headline);
            Assert.Contains(Line, view.Texts);
            hold.LetGo();
            await reads;
        }

        await Compressed(app);
        Assert.Equal((StatusKind.Ok, "Backed up Game 0"), (page.Status.Kind, page.Status.Headline));
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        view.LayOut();
        Assert.Contains(Line, view.Texts);
        var text = view.All<TextBlock>().Single(each => each.Text == Line);
        Assert.Contains("Back up again: two equal copies mean another printing.", (string)text.ToolTip, StringComparison.Ordinal);

        // What stands under it doesn't move as the list is clicked; the line goes with the next news.
        var list = view.Place(view.Named<ListView>("Backed-up discs"));
        Private.Call(page, "Seen");
        view.LayOut();
        Assert.Equal(list, view.Place(view.Named<ListView>("Backed-up discs")));
        app.Discs.Put(null);
        await BackupTests.Look(app);
        view.LayOut();
        Assert.Equal("Insert a PS2 disc", page.Status.Headline);
        Assert.DoesNotContain(view.Texts, text => text.StartsWith("Earlier", StringComparison.Ordinal));
    });

    // The disc of the warning backed up again: that is about it, and the new copy has its own news.
    [Fact]
    public Task BackingTheDiscUpAgainIsDoingSomethingAboutIt() => Ui.Run(async () =>
    {
        using var app = App();
        app.Choose = _ => 0;
        await BackUp(app);
        var page = app.Main.Backup;
        await BackUp(app, "SLUS_200.02");
        using var view = new PageView(page, app.Main);
        Assert.Contains("Earlier: Game SLUS-20001 isn't checked yet", view.Texts);
        await PutIn(app, "SLUS_200.01");
        Assert.True(page.CanBackUpAgain);
        page.BackUpAgainCommand.Execute(null);
        await BackupTests.Ended(app);
        await Compressed(app);
        view.LayOut();
        Assert.Equal("Backed up Game SLUS-20001; not checked yet", page.Status.Headline);
        Assert.Contains("Earlier: Game SLUS-20002 isn't checked yet", view.Texts);
    });

    // Converted by hand, a copy says so in green, but over no other disc's warning; and one that couldn't be converted is a warning of its own.
    [Fact]
    public Task AConversionByHandTakesNoOtherDiscsWarningAway() => Ui.Run(async () =>
    {
        using var app = App(null, _x);
        app.Backup("SLUS_200.05", "By hand");
        app.Backup("SLUS_200.06", "Not to be done");
        var page = app.Main.Backup;
        page.RefreshList();
        void Convert(string name)
        {
            page.SetPicked([.. page.Backups.Where(row => row.Name == name)]);
            page.ConvertToChdCommand.Execute(null);
        }

        // Its iso waits for the install that reads it, and that for another one: the disc is backed up in between.
        await app.Pick(_x);
        using (var game = await DrivesTests.Running(app, _x))
        {
            page.SetPicked([.. page.Backups.Where(row => row.Name == "By hand")]);
            page.InstallBackupCommand.Execute(null);
            await Ui.Until(() => page.IsInstalling);
            Convert("By hand");
            Assert.Equal("Converting 1 copy to CHD", page.Status.Headline);
            await Ui.Until(() => page.Backups.Any(row => row.Activity == "Compressed; waits for the install"));
            await PutIn(app, "SLUS_200.01");
            page.BackUpCommand.Execute(null);
            await Ui.Until(() => !page.IsWorking);
            game.LetGo();
            await BackupTests.Ended(app);
        }

        const string Bad = "Backed up Game SLUS-20001; not checked yet";
        await Compressed(app);
        Assert.All(page.Backups.Where(row => row.Name != "Not to be done"), row => Assert.Equal("CHD", row.FormatLabel));
        Assert.Equal((StatusKind.Warn, Bad), (page.Status.Kind, page.Status.Headline));

        Directory.CreateDirectory(new DiscBackupFiles(app.Made("Backups"), "Not to be done").ChdPart);
        Convert("Not to be done");
        await Compressed(app);
        Assert.Equal((StatusKind.Warn, "Not to be done wasn't compressed"), (page.Status.Kind, page.Status.Headline));
        await app.Settled();
    });

    // By hand and with nothing else to say, the page says what became of it, as before.
    [Fact]
    public Task AConversionByHandSaysWhatItDid() => Ui.Run(async () =>
    {
        using var app = App();
        app.Backup("SLUS_200.05", "Kept");
        var page = app.Main.Backup;
        page.RefreshList();
        page.SetPicked([.. page.Backups]);
        page.ConvertToChdCommand.Execute(null);
        await Compressed(app);
        Assert.Equal((StatusKind.Ok, "Compressed Kept"), (page.Status.Kind, page.Status.Headline));
        page.SetPicked([.. page.Backups]);
        page.ConvertToImageCommand.Execute(null);
        await Compressed(app);
        Assert.Equal((StatusKind.Ok, "Converted Kept"), (page.Status.Kind, page.Status.Headline));
    });

    // One that fails before the press is over, as with a copy deleted since the list was read, isn't said to run after that.
    [Fact]
    public Task AConversionThatFailsAtOnceIsntSaidToRun() => Ui.Run(async () =>
    {
        using var app = App();
        app.Backup("SLUS_200.05", "Gone");
        var page = app.Main.Backup;
        page.RefreshList();
        page.SetPicked([.. page.Backups]);
        File.Delete(new DiscBackupFiles(app.Made("Backups"), "Gone").Image);
        page.ConvertToChdCommand.Execute(null);
        Assert.Equal((StatusKind.Warn, "Gone wasn't compressed", string.Empty), (page.Status.Kind, page.Status.Headline, page.Earlier));
        await Compressed(app);
        await app.Settled();
    });

    // The disc put in again showed green: "This disc is backed up", whatever its copy was like.
    [Theory]
    [InlineData(true, StatusKind.Ok, ", as Earlier. Back up again")]
    [InlineData(false, StatusKind.Warn, "The copy, Earlier, doesn't match Redump. Back up again")]
    public Task ADiscBackedUpBadlySaysSoWhenItIsPutInAgain(bool matches, StatusKind kind, string said) => Ui.Run(async () =>
    {
        using var app = App();
        app.RedumpLists(TestApp.Disc(matches ? "SLUS_200.01" : "SLUS_200.02", Sectors));
        app.Backup("SLUS_200.01", "Earlier", TestApp.Disc("SLUS_200.01", Sectors));
        app.Main.Backup.RefreshList();
        await PutIn(app, "SLUS_200.01");
        Assert.Equal((kind, "This disc is backed up"), (app.Main.Backup.Status.Kind, app.Main.Backup.Status.Headline));
        Assert.Contains(said, app.Main.Backup.Status.Detail, StringComparison.Ordinal);
    });

    // Its own warning isn't there a second time, as "Earlier", when the disc is put in again.
    [Fact]
    public Task ADiscPutInAgainSaysItsWarningOnce() => Ui.Run(async () =>
    {
        using var app = App();
        app.RedumpLists(TestApp.Disc("SLUS_200.02", Sectors));
        var page = app.Main.Backup;
        await BackUp(app);
        app.Discs.Put(null);
        await Look(app);
        await PutIn(app, "SLUS_200.01");
        Fits(app);
        Assert.Equal((StatusKind.Warn, "This disc is backed up", string.Empty), (page.Status.Kind, page.Status.Headline, page.Earlier));
        await PutIn(app, "SLUS_200.03");
        Assert.Equal(("Ready to back up", "Earlier: Game SLUS-20001 doesn't match Redump"), (page.Status.Headline, page.Earlier));
    });

    // An install from the page that failed was a white line in the disc map's place, under "Insert a PS2 disc".
    [Fact]
    public Task AnInstallThatFailedIsThePagesNews() => Ui.Run(async () =>
    {
        string host;
        using (Ps2Tests.Ps2(out host))
        {
        }

        using var app = App(before => Ps2Tests.At(before, host));
        app.Backup("SLUS_200.05", "Kept");
        var page = app.Main.Backup;
        page.RefreshList();
        await Fail(app);
        Assert.Equal((StatusKind.Warn, "Game SLUS-20005 wasn't installed"), (page.Status.Kind, page.Status.Headline));
        // Nobody knows yet that it is whole: it isn't checked.
        Assert.EndsWith(" The copy stays on this PC: Connect, then Install on PS2.", page.Status.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("looks for it on your network", page.Status.Detail, StringComparison.Ordinal);
        Assert.False(page.HasInstallLine, page.InstallLine);
        Assert.False(page.HasPanel);

        Fits(app);

        Assert.Contains(app.Log.Recent, line => line.Contains("Back up discs: Game SLUS-20005 wasn't installed.", StringComparison.Ordinal));

        // Pressed again it is gone while the install runs, and there again as that fails too.
        page.SetPicked([.. page.Backups]);
        page.InstallBackupCommand.Execute(null);
        Assert.Equal("Insert a PS2 disc", page.Status.Headline);
        await BackupTests.Ended(app);
        await Ui.Until(() => page.Status.Kind == StatusKind.Warn);

        // Nobody keeps going: the next disc is where the person is now.
        using var view = new PageView(page, app.Main);
        await PutIn(app, "SLUS_200.02");
        view.LayOut();
        Assert.Equal("Ready to back up", page.Status.Headline);
        Assert.DoesNotContain(view.Texts, text => text.StartsWith("Earlier", StringComparison.Ordinal));
    });

    // Cancelled right before the install came to its game, by Cancel or as its disc's copy stopped, it didn't fail: "wasn't installed", and that its copy
    // goes on, took the place of why the copy stopped.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnInstallCancelledBeforeItsGameDidntFail(bool byItsCopy) => Ui.Run(async () =>
    {
        using var app = App(null, _x);
        app.Backup("SLUS_200.05", "Kept");
        await app.Pick(_x);
        var page = app.Main.Backup;
        page.RefreshList();
        using var begun = new ManualResetEventSlim();
        using var cancelled = new ManualResetEventSlim();
        Private.Set(app.Main.Install, "_redump", (Func<RedumpDat?>)(() =>
        {
            begun.Set();
            cancelled.Wait(TimeSpan.FromSeconds(20));
            return null;
        }));
        if (byItsCopy)
        {
            page.AlsoInstall = true;
            await PutIn(app, "SLUS_200.01");
            app.Discs.Reading = sector =>
            {
                if (sector > 600)
                {
                    begun.Wait(TimeSpan.FromSeconds(20));
                    throw new IOException("The disc went.");
                }
            };
            page.BackUpCommand.Execute(null);
            await Ui.Until(() => page.Status.Kind == StatusKind.Error);
        }
        else
        {
            page.SetPicked([.. page.Backups]);
            page.InstallBackupCommand.Execute(null);
            await Ui.Until(() => begun.IsSet);
            page.CancelInstallCommand.Execute(null);
        }

        var said = page.Status.Headline;
        cancelled.Set();
        await BackupTests.Ended(app);
        Assert.Equal((byItsCopy ? "The backup stopped" : "Insert a PS2 disc", said, string.Empty), (said, page.Status.Headline, page.Earlier));
        Assert.StartsWith("The install of Game SLUS-2000" + (byItsCopy ? "1 on " : "5 on "), page.InstallLine, StringComparison.Ordinal);
        await app.Settled();
    });

    // With Keep going nobody may be there: it stays until somebody did something on the page.
    [Fact]
    public Task WithKeepGoingAFailedInstallWaitsToBeSeen() => Ui.Run(async () =>
    {
        string host;
        using (Ps2Tests.Ps2(out host))
        {
        }

        using var app = App(before => Ps2Tests.At(before, host));
        var page = app.Main.Backup;
        page.KeepGoing = page.AlsoInstall = true;
        app.RedumpLists(TestApp.Disc("SLUS_200.01", Sectors));
        await PutIn(app, "SLUS_200.01");
        await BackupTests.Ended(app);
        await Compressed(app);

        // The copy itself is fine, so what failed is the news of the two; it matches, so it is whole.
        Assert.Equal((StatusKind.Warn, "Game SLUS-20001 wasn't installed"), (page.Status.Kind, page.Status.Headline));
        Assert.Contains(" The copy on this PC is whole", page.Status.Detail, StringComparison.Ordinal);

        page.AlsoInstall = false;
        await PutIn(app, "SLUS_200.02");
        await Compressed(app);
        using var view = new PageView(page, app.Main);
        Assert.Equal("Backed up Game SLUS-20002, but it doesn't match Redump", page.Status.Headline);
        Assert.Contains("Earlier: Game SLUS-20001 wasn't installed", view.Texts);
    });

    // What was installed says how to play it, as Install does; the name of its partition or its file is for Logs.
    [Fact]
    public Task AnInstallThatWorkedSaysHowToPlay() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = App(before => Ps2Tests.At(before, host), _x);
        app.Backup("SLUS_200.05", "Kept");
        app.Main.Backup.RefreshList();
        await Fail(app);
        Assert.Equal(
            "Game SLUS-20005 is on the PS2. To play: press START on the PS2 to leave Loadout Bay, then open OPL. The game is in its hard disk list.",
            app.Main.Backup.InstallLine);
        Assert.Contains(app.Log.Recent, line => line.Contains("Back up discs: Game SLUS-20005 is installed on the PS2 as PP.SLUS-20005", StringComparison.Ordinal));
        await app.Settled();

        await app.Pick(_x);
        await Fail(app);
        Assert.Equal("Game SLUS-20005 is on " + On(_x) + ". To play: press Eject " + _x.Letter + ", plug the stick into the PS2, then open OPL.", app.Main.Backup.InstallLine);
        Assert.True(app.Main.Backup.OffersInstallEject);

        // Its Eject is a button, as the first page's is.
        using var view = new PageView(app.Main.Backup, app.Main);
        Assert.True(view.Button("Eject " + _x.Letter).ActualHeight >= 30);
        await app.Settled();
    });

    // "Select its copy below, then Install on PS2", of a disc that is there: a second install of 4 GB for nothing.
    [Fact]
    public Task ADiscThatIsThereTooIsNotSentToTheListToInstallIt() => Ui.Run(async () =>
    {
        TestApp.GameOn(_x, "SLUS_200.01", "Game SLUS-20001");
        using var app = App(null, _x);
        app.Backup("SLUS_200.01", "Earlier", TestApp.Disc("SLUS_200.01", Sectors));
        app.Backup("SLUS_200.02", "Second", TestApp.Disc("SLUS_200.02", Sectors));
        await app.Pick(_x);
        var page = app.Main.Backup;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        page.RefreshList();
        page.AlsoInstall = true;
        await PutIn(app, "SLUS_200.01");
        Assert.Equal("The copy, Earlier, isn't checked against Redump yet. It's on " + On(_x) + " too.", page.Status.Detail);

        // The other one, until its install has ended.
        await PutIn(app, "SLUS_200.02");
        Assert.EndsWith(" Select its copy below, then Install to " + _x.Letter + ".", page.Status.Detail, StringComparison.Ordinal);
        page.SetPicked([.. page.Backups.Where(row => row.Name == "Second")]);
        page.InstallBackupCommand.Execute(null);
        await Ui.Until(() => page.InstallLine.StartsWith("Game SLUS-20002 is on ", StringComparison.Ordinal));
        await Ui.Until(() => page.Status.Detail.EndsWith(" It's on " + On(_x) + " too.", StringComparison.Ordinal));
        await app.Settled();
    });

    // "Delete" asks before it does anything, as every other "Delete…" does.
    [Fact]
    public Task DeleteSaysThatItAsks() => Ui.Run(() =>
    {
        using var app = App();
        app.Backup("SLUS_200.05", "Kept");
        app.Main.Backup.RefreshList();
        using var view = new PageView(app.Main.Backup, app.Main);
        view.Button("D_elete…");
    });

    // Alt+C and Alt+G open these menus from the list: WPF gives the keyboard back to where it was, so Esc ended on the list's row.
    [Fact]
    public Task AMenuOpenedByItsLetterGivesTheKeyboardToItsButton() => Ui.Run(() =>
    {
        using var app = App();
        app.Backup("SLUS_200.05", "Kept");
        var page = app.Main.Backup;
        page.RefreshList();
        page.AlsoInstall = true;
        using var view = new PageView(page, app.Main);
        foreach (var name in new[] { page.ChangeKeptName, page.ChangeAddsName })
        {
            var button = view.All<Button>().Single(each => AutomationProperties.GetName(each) == name);
            var scope = FocusManager.GetFocusScope(button);
            FocusManager.SetFocusedElement(scope, null);
            MainWindow.FocusToComeBackTo(button);
            Assert.Same(button, FocusManager.GetFocusedElement(scope));
        }
    });

    private static TestApp App(Action<TestApp>? also = null, params DriveTarget[] drives) => new(
        before =>
        {
            before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFormats = BackupFormats.Defaults });
            also?.Invoke(before);
        },
        drives);

    // All of the news can be read in the smallest window: what to do stands last.
    internal static void Fits(TestApp app) => Ui.AtEachNow(() =>
    {
        var page = app.Main.Backup;
        using var small = new PageView(page, app.Main, 960, 640);
        var detail = small.All<TextBlock>().FirstOrDefault(text => text.Text.Replace('\u00A0', ' ') == page.Status.Detail.Replace('\u00A0', ' '));
        Assert.True(detail is not null, page.Status.Detail + " isn't among " + string.Join(" | ", small.Texts.Where(text => text.Length > 30)));
        var whole = TextProbe.Like(detail).LinesOf(detail.Text, detail.ActualWidth) * detail.LineHeight;
        Assert.True(whole <= detail.ActualHeight + 1, whole + " in " + detail.ActualHeight + " at " + (Ui.Scaling * 100) + " %: " + detail.Text);
    });

    // The page's install of the one copy, to its end.
    private static async Task Fail(TestApp app)
    {
        var page = app.Main.Backup;
        page.SetPicked([.. page.Backups]);
        var began = false;
        page.PropertyChanged += (_, _) => began |= page.IsInstalling;
        page.InstallBackupCommand.Execute(null);
        await Ui.Until(() => began);
        await BackupTests.Ended(app);
        await Ui.Idle();
    }

    // The chd of this disc's copy can't be made: its place is taken by a folder.
    private static void NoChdFor(TestApp app, string id)
    {
        Assert.True(DiscId.TryParse(id, out var disc));
        Directory.CreateDirectory(new DiscBackupFiles(app.Made("Backups"), DiscBackupFiles.NameFor("Game " + disc.Canonical, disc)).ChdPart);
    }

    private static async Task BackUp(TestApp app, string id = "SLUS_200.01")
    {
        await PutIn(app, id);
        app.Main.Backup.BackUpCommand.Execute(null);
        await BackupTests.Ended(app);
        await Compressed(app);
    }

    private static async Task PutIn(TestApp app, string id)
    {
        app.Discs.Put(TestApp.Disc(id, Sectors));
        await Look(app);
    }

    // Once the look its timer began, or its start, is over: a second one beside that looks at nothing.
    private static async Task Look(TestApp app)
    {
        await Ui.Until(() => !(bool)Private.Get(app.Main.Backup, "_looking")!);
        await BackupTests.Look(app);
    }

    private static async Task Compressed(TestApp app)
    {
        await Ui.Until(() => app.Main.Backup.Writes.Count == 0 && !app.Main.Backup.IsWorking);
        await Ui.Idle();
    }

    private static string On(DriveTarget drive) => InstallTarget.NameOf(drive);
}
