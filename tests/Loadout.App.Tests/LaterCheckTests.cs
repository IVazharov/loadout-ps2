using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using Loadout.App.Controls;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// "The copy is checked when Loadout next gets the list", which the page has said since 0.11: a copy made without the internet stayed "Not checked yet"
/// for good. It is checked now as the page is first shown, and after a backup that got the list, and takes Redump's name unless something uses it.
/// </summary>
public sealed class LaterCheckTests
{
    private const int Sectors = 1200;

    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);

    private static byte[] One => TestApp.Disc("SLUS_200.01", Sectors);

    private static byte[] Two => TestApp.Disc("SLUS_200.02", Sectors);

    // A match has its row's word for it; a copy that doesn't match is a warning somebody must see.
    [Theory]
    [InlineData("SLUS_200.01", Sectors, "Game 0", "Matches Redump", "Insert a PS2 disc")]
    [InlineData("SLUS_200.02", Sectors, "Shrek 2 [SLUS-20001]", "Doesn't match", "Shrek 2 [SLUS-20001] doesn't match Redump")]
    [InlineData("SLUS_200.02", Sectors + 16, "Shrek 2 [SLUS-20001]", "Not in Redump", "Insert a PS2 disc")]
    public Task ACopyThatWaitedIsCheckedAsThePageIsShown(string listed, int sectors, string name, string result, string headline) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "Shrek 2 [SLUS-20001]", One);
        app.RedumpLists(TestApp.Disc(listed, sectors));
        Show(app);
        await Checked(app);

        var row = Assert.Single(app.Main.Backup.Backups);
        Assert.Equal((name, result), (row.Name, row.ResultLabel));
        Assert.Equal(name, Assert.Single(DiscBackupLibrary.List(app.Made("Backups"))).Files.Name);
        Assert.Equal((headline, string.Empty), (app.Main.Backup.Status.Headline, app.Main.Backup.Earlier));
        Assert.Contains(result == "Matches Redump" ? "1 VERIFIED" : "1 DISC", app.Main.Backup.Summary, StringComparison.Ordinal);
        Assert.Single(app.Net.Asked);
        if (headline.StartsWith("Shrek", StringComparison.Ordinal))
        {
            Assert.Equal(StatusKind.Warn, app.Main.Backup.Status.Kind);
            DiscNewsTests.Fits(app);
        }

        // Logs and the copy's report say when it was checked, and what it is named.
        var said = "Checked Shrek 2 [SLUS-20001], which waited for Redump's list: ";
        Assert.Contains(app.Log.Recent, line => line.Contains(said, StringComparison.Ordinal) && line.EndsWith(name == "Game 0" ? "it matches Redump, and is named Game 0 now." : ".", StringComparison.Ordinal));
        Assert.Contains("== Checking against Redump's list", File.ReadAllText(row.Backup.Files.Report), StringComparison.Ordinal);
    });

    // Offline nothing is said, and it isn't asked at every look at the page; the next backup that gets the list checks it.
    [Fact]
    public Task WithoutTheInternetItWaitsForTheNextBackup() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "Shrek 2 [SLUS-20001]", One);
        var page = app.Main.Backup;
        Show(app);
        await Ui.Until(() => app.Net.Asked.Count == 1);
        await Ui.Idle();
        Assert.Equal(("Insert a PS2 disc", string.Empty, "Not checked yet"), (page.Status.Headline, page.Earlier, Assert.Single(page.Backups).ResultLabel));
        app.Main.SelectedPage = app.Main.Pages[0];
        Show(app);
        await Ui.Idle();
        Assert.Single(app.Net.Asked);

        app.RedumpLists(One, Two);
        await BackUp(app, "SLUS_200.02");
        await Checked(app);
        Assert.Equal(["Game 0", "Game 1"], page.Backups.Select(row => row.Name).Order());
        Assert.Equal(("Backed up Game 1", string.Empty), (page.Status.Headline, page.Earlier));
        Assert.Equal(2, app.Net.Asked.Count);
    });

    // Nothing waits for the list, or it alone is no help, as the copy was never hashed: Loadout asks the internet for nothing.
    [Fact]
    public Task WithNothingToCheckTheListIsNotAskedFor() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "Never hashed", One);
        File.Delete(new DiscBackupFiles(app.Made("Backups"), "Never hashed").Hashes);
        app.Backup("SLUS_200.02", "Half", Two, half: true);
        app.RedumpLists(One);
        app.Backup("SLUS_200.01", "Known", One);
        Show(app);
        await Ui.Idle();
        Assert.Empty(app.Net.Asked);
    });

    // The backup after it has its own news: the warning stands under it, and that the copy isn't checked yet is over.
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "Earlier: Game SLUS-20001 [SLUS-20001] doesn't match Redump")]
    public Task TheNextBackupSaysWhatCameOfTheOneBefore(bool matches, string earlier) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Show(app);
        var page = app.Main.Backup;
        await BackUp(app, "SLUS_200.01");
        Assert.Equal("Backed up Game SLUS-20001; not checked yet", page.Status.Headline);
        app.RedumpLists(matches ? [Two, One] : [Two]);
        await BackUp(app, "SLUS_200.02");
        await Checked(app);
        Assert.Equal(("Backed up Game 0", earlier), (page.Status.Headline, page.Earlier));
    });

    // Its disc is still in the drive, and the status is that it isn't checked: it says what is so now, and Details opens its report as before.
    [Theory]
    [InlineData(true, StatusKind.Ok, "This disc is backed up", ", as Game 0. Back up again")]
    [InlineData(false, StatusKind.Warn, "Game SLUS-20001 [SLUS-20001] doesn't match Redump", "Two equal copies mean another printing.")]
    public Task ThatItIsntCheckedGivesWay(bool matches, StatusKind kind, string headline, string detail) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var page = app.Main.Backup;
        await BackUp(app, "SLUS_200.01");
        Assert.Equal((StatusKind.Warn, "Backed up Game SLUS-20001; not checked yet"), (page.Status.Kind, page.Status.Headline));
        app.RedumpLists(matches ? One : Two);
        Show(app);
        await Checked(app);
        Assert.Equal((kind, headline, string.Empty), (page.Status.Kind, page.Status.Headline, page.Earlier));
        Assert.Contains(detail, page.Status.Detail, StringComparison.Ordinal);
        Assert.True(page.HasDetails);
        Assert.Equal(Assert.Single(page.Backups).Backup.Files.Report, Private.Get(page, "_detailsReport"));
    });

    // Three at once are one warning, not the last of them with two behind it; and one less once a disc of them is backed up again.
    [Fact]
    public Task SeveralThatDontMatchAreOneWarning() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Choose = _ => 0;
        string[] three = ["SLUS_200.01", "SLUS_200.03", "SLUS_200.04"];
        foreach (var id in three)
        {
            app.Backup(id, "Bad " + id[^2..], TestApp.Disc(id, Sectors));
        }

        app.RedumpLists(Two);
        Show(app);
        await Checked(app);
        var page = app.Main.Backup;
        Assert.Equal((StatusKind.Warn, "3 copies don't match Redump", string.Empty), (page.Status.Kind, page.Status.Headline, page.Earlier));
        DiscNewsTests.Fits(app);

        using var view = new PageView(page, app.Main);
        await PutIn(app, "SLUS_200.02");
        view.LayOut();
        const string Line = "Earlier: 3 copies don't match Redump";
        Assert.Equal("Ready to back up", page.Status.Headline);
        Assert.Contains("Bad 01\nBad 03\nBad 04\n", (string)view.All<TextBlock>().Single(each => each.Text == Line).ToolTip, StringComparison.Ordinal);

        await PutIn(app, "SLUS_200.03");
        page.BackUpAgainCommand.Execute(null);
        await BackupTests.Ended(app);
        Assert.Equal("Earlier: 2 copies don't match Redump", page.Earlier);

        // Somebody goes about in the list: it was seen, and goes with the next news.
        Private.Call(page, "Seen");
        await PutIn(app, "SLUS_200.02");
        Assert.Equal(string.Empty, page.Earlier);
    });

    // What uses the copy goes by its name or its path. It keeps both until the next time; the one after it, which keeps its name anyway, is checked.
    [Theory]
    [InlineData("queue")]
    [InlineData("adding")]
    [InlineData("looked at")]
    [InlineData("install")]
    [InlineData("converting")]
    [InlineData("again")]
    [InlineData("question")]
    [InlineData("open")]
    [InlineData("held")]
    public Task ACopyThatIsUsedKeepsItsName(string by) => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        app.Backup("SLUS_200.01", "A used one", One);
        app.Backup("SLUS_200.02", "Z free", Two);
        app.Choose = _ => 1;
        await app.Pick(_x);
        var page = app.Main.Backup;
        page.RefreshList();
        var used = page.Backups[0].Backup.Files;
        var over = new List<Func<Task>>();
        var held = 0;
        void Pick() => page.SetPicked([page.Backups[0]]);
        switch (by)
        {
            case "queue":
                app.Main.Install.Add([used.Image]);
                await Ui.Until(() => app.Main.Install.Items.Count == 1 && !app.Main.Install.IsWorking);
                over.Add(() => Done(() => app.Main.Install.ForgetFiles([used.Image])));
                break;
            case "adding":
            case "looked at":
                var titles = new TaskCompletionSource();
                app.TitlesWait = titles.Task;
                if (by == "adding")
                {
                    app.Main.Install.Add([used.Image]);
                    await Ui.Until(() => app.Main.Install.Status.Headline == "Looking up titles");
                }
                else
                {
                    Pick();
                    page.InstallBackupCommand.Execute(null);
                }

                over.Add(async () =>
                {
                    titles.SetResult();
                    await Ui.Until(() => app.Main.Install.Items.Count == 1);
                    await BackupTests.Ended(app);
                    app.Main.Install.ForgetFiles([used.Image]);
                    ((List<Loadout.Images.QueuePreviewItem>)Private.Get(app.Main.Install, "_scanned")!).Clear();
                });
                break;
            case "install":
            case "converting":
                // Its install waits for another one, and its iso, compressed already, for that install.
                var game = await DrivesTests.Running(app, _x);
                Pick();
                page.InstallBackupCommand.Execute(null);
                await Ui.Until(() => page.IsInstalling);
                if (by == "converting")
                {
                    page.ConvertToChdCommand.Execute(null);
                    await Ui.Until(() => page.Backups[0].Activity == "Compressed; waits for the install");
                    page.CancelInstallCommand.Execute(null);
                    await Ui.Until(() => !page.IsInstalling);
                }

                over.Add(async () =>
                {
                    page.CancelInstallCommand.Execute(null);
                    game.LetGo();
                    await BackupTests.Ended(app);
                    await Ui.Until(() => page.Writes.Count == 0);
                    game.Dispose();
                });
                break;
            case "again":
                var hold = BackupTests.Hold(app);
                await PutIn(app, "SLUS_200.01");
                page.BackUpAgainCommand.Execute(null);
                await Ui.Until(() => hold.IsHeld);
                over.Add(async () =>
                {
                    hold.LetGo();
                    await BackupTests.Ended(app);
                    hold.Dispose();
                });
                break;
            case "question":
                ComponentDispatcher.PushModal();
                over.Add(() => Done(ComponentDispatcher.PopModal));
                break;
            case "open":
                var open = new FileStream(used.Image, FileMode.Open, FileAccess.Read, FileShare.Read);
                over.Add(() => Done(open.Dispose));
                break;
            case "held":
                page.FolderHeld = _ => app.Net.Asked.Count > 0 && ++held > 0 ? "it is being ejected" : null;
                over.Add(() => Done(() => page.FolderHeld = null));
                break;
        }

        app.RedumpLists(One);
        try
        {
            Show(app);
            await Ui.Until(() => by == "held" ? held == 2 : page.Backups.Any(row => row is { Name: "Z free", Result: DiscBackupResult.DoesNotMatchRedump }));
            await Ui.Idle();
            await Ui.Idle();
            Assert.Equal(("A used one", DiscBackupResult.NotCheckedYet), (page.Backups[0].Name, page.Backups[0].Result));
            Assert.True(File.Exists(used.Image));
            Assert.True(File.Exists(used.Hashes));
        }
        finally
        {
            foreach (var each in over)
            {
                await each();
            }
        }

        if (by == "again")
        {
            // Replaced as it was asked, by the name it was asked with.
            Assert.Contains("A used one.iso", app.Recycled);
            Assert.Equal(["A used one", "Z free"], page.Backups.Select(row => row.Name).Order());
            return;
        }

        // The next time: a start's, with nothing in the way.
        Private.Set(page, "_askedForWaiting", false);
        app.Main.SelectedPage = app.Main.Pages[0];
        Show(app);
        await Checked(app);
        Assert.Equal([("Game 0", DiscBackupResult.MatchesRedump), ("Z free", DiscBackupResult.DoesNotMatchRedump)], page.Backups.Select(row => (row.Name, row.Result)).Order());
        await app.Settled();
    });

    // Files copies from this PC to the PS2 one after another, each opened only at its turn: renamed before that, a copy would be missing for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACopyThatFilesSendsKeepsItsName(bool withItsFolder) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Backup("SLUS_200.01", "Used", One);
        app.Backup("SLUS_200.02", "Free", Two);
        app.Main.Backup.RefreshList();
        var tab = await Ps2Tests.OpenFiles(app);
        bool IsUsed(string name) => (bool)Private.Call(app.Main.Backup, "IsUsed", app.Main.Backup.Backups.Single(row => row.Name == name).Backup)!;
        Assert.Equal((false, false), (IsUsed("Used"), IsUsed("Free")));

        var seen = new List<(bool, bool)>();
        app.Main.Setup.PropertyChanged += (_, _) =>
        {
            if (tab.JobRuns)
            {
                seen.Add((IsUsed("Used"), IsUsed("Free")));
            }
        };
        tab.Drop(tab.DropOn(null)!, [withItsFolder ? app.Made("Backups") : new DiscBackupFiles(app.Made("Backups"), "Used").Image]);
        await Ui.Until(() => seen.Count > 0 && !tab.JobRuns);
        await Ui.Idle();
        Assert.Equal((true, withItsFolder), seen[^1]);
        Assert.Equal((false, false), (IsUsed("Used"), IsUsed("Free")));
    });

    // Its drive was full right after it had its new name: the row, the news and Details follow that, and the next time ends it.
    [Fact]
    public Task ACopyWhoseResultCantBeWrittenIsFollowedToItsNewName() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var page = app.Main.Backup;
        await BackUp(app, "SLUS_200.01");
        Assert.Equal("Backed up Game SLUS-20001; not checked yet", page.Status.Headline);
        var full = Directory.CreateDirectory(new DiscBackupFiles(app.Made("Backups"), "Game 0").Hashes + ".new");
        app.RedumpLists(One, Two);
        Show(app);
        await Ui.Until(() => page.Backups.Any(row => row.Name == "Game 0"));
        await Ui.Idle();
        Assert.Equal(("Game 0", "Not checked yet"), (Assert.Single(page.Backups).Name, page.Backups[0].ResultLabel));
        Assert.Equal(("Backed up Game SLUS-20001; not checked yet", "Game 0"), (page.Status.Headline, page.SelectedBackup?.Name));
        Assert.True(File.Exists((string)Private.Get(page, "_detailsReport")!));
        Assert.Contains(app.Log.Recent, line => line.Contains(" is named Game 0 now, as in Redump's list, but its result could not be written: ", StringComparison.Ordinal));

        full.Delete();
        await BackUp(app, "SLUS_200.02");
        await Checked(app);
        Assert.Equal([("Game 0", "Matches Redump"), ("Game 1", "Matches Redump")], page.Backups.Select(row => (row.Name, row.ResultLabel)).Order());
        Assert.Equal(("Backed up Game 1", string.Empty), (page.Status.Headline, page.Earlier));
    });

    // A bad copy deleted in File Explorer: with no row left to click, the page went on about it for good.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhatWasSaidOfACopyGoesWithIt(bool behindAnother) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "Bad", One);
        app.Backup("SLUS_200.03", "Worse", TestApp.Disc("SLUS_200.03", Sectors));
        app.RedumpLists(Two);
        Show(app);
        await Checked(app);
        var page = app.Main.Backup;
        Assert.Equal("2 copies don't match Redump", page.Status.Headline);
        if (behindAnother)
        {
            await PutIn(app, "SLUS_200.02");
        }

        (string, string) Said() => (page.Status.Headline, page.Earlier);

        // With the drive out nothing is known of them.
        var folder = app.Made("Backups");
        Directory.Move(folder, folder + " away");
        page.RefreshList();
        Assert.Empty(page.Backups);
        Assert.Equal(behindAnother ? ("Ready to back up", "Earlier: 2 copies don't match Redump") : ("2 copies don't match Redump", string.Empty), Said());
        Directory.Move(folder + " away", folder);
        page.RefreshList();

        Delete("Worse");
        Assert.Equal(behindAnother ? ("Ready to back up", "Earlier: Bad doesn't match Redump") : ("Bad doesn't match Redump", string.Empty), Said());
        Delete("Bad");
        Assert.Equal((behindAnother ? "Ready to back up" : "Insert a PS2 disc", string.Empty), Said());

        void Delete(string name)
        {
            foreach (var file in Directory.GetFiles(folder, name + ".*"))
            {
                File.Delete(file);
            }

            page.RefreshList();
        }
    });

    // The row stays selected under its new name, its game is on the drive as before, and its install finds the file.
    [Fact]
    public Task ARenamedCopyIsFoundAsBefore() => Ui.Run(async () =>
    {
        TestApp.GameOn(_x, "SLUS_200.01", "Game SLUS-20001");
        using var app = new TestApp(_x);
        app.Backup("SLUS_200.01", "Shrek 2 [SLUS-20001]", One);
        app.Backup("SLUS_200.02", "Other", Two);
        await app.Pick(_x);
        var page = app.Main.Backup;
        page.RefreshList();
        using var view = new PageView(page, app.Main);
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        app.RedumpLists(One, Two);
        var list = app.Net.Answers!;
        app.Net.Answers = async request =>
        {
            await answer.Task;
            return await list(request);
        };
        Show(app);
        await Ui.Until(() => app.Net.Asked.Count == 1);
        view.LayOut();
        var rows = view.Named<ListView>("Backed-up discs");
        rows.SelectedItem = page.Backups[1];
        page.SetPicked([page.Backups[1]]);
        var row = page.SelectedBackup;
        Assert.Equal(("Shrek 2 [SLUS-20001]", true), (row?.Name, row?.OnPs2));

        answer.SetResult(new HttpResponseMessage());
        await Checked(app);
        view.LayOut();
        Assert.Same(row, page.SelectedBackup);
        Assert.Same(row, rows.SelectedItem);
        Assert.Equal(("Game 0", true, "Matches Redump"), (row!.Name, row.OnPs2, row.ResultLabel));
        Assert.Contains("Game 0", view.Texts);
        Assert.DoesNotContain("Shrek 2 [SLUS-20001]", view.Texts);
        page.RefreshList();
        Assert.Equal("Game 0", page.SelectedBackup?.Name);

        page.SetPicked([.. page.Backups.Where(each => each.Name == "Game 1")]);
        page.InstallBackupCommand.Execute(null);
        await Ui.Until(() => page.InstallLine.StartsWith("Game SLUS-20002 is on ", StringComparison.Ordinal));
        await app.Settled();
    });

    // A copy marked to be converted, which waits for a press as Settings has it, is marked under its new name too.
    [Fact]
    public Task ACopyMarkedToBeConvertedStaysMarked() => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { ResumeConversions = false }));
        app.Backup("SLUS_200.01", "Shrek 2 [SLUS-20001]", One);
        File.WriteAllText(new DiscBackupFiles(app.Made("Backups"), "Shrek 2 [SLUS-20001]").ChdPending, DiscBackupLibrary.ConvertMark);
        app.RedumpLists(One);
        Show(app);
        await Checked(app);
        var row = Assert.Single(app.Main.Backup.Backups);
        Assert.Equal(("Game 0", "Waiting to compress"), (row.Name, row.ResultLabel));
        Private.Call(app.Main.Backup, "ShowConverting");
        Assert.Equal("Waiting to compress", row.ResultLabel);
        Assert.True(File.Exists(row.Backup.Files.ChdPending));
    });

    // The copy's files went between the list and the check, as with their drive: nothing is made in their place.
    [Fact]
    public Task ACopyThatIsGoneLeavesNothingBehind() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "A gone one", One);
        app.Backup("SLUS_200.02", "Z free", Two);
        app.RedumpLists(One, Two);
        var list = app.Net.Answers!;
        app.Net.Answers = request =>
        {
            foreach (var file in Directory.GetFiles(app.Made("Backups"), "A gone one.*"))
            {
                File.Delete(file);
            }

            return list(request);
        };
        Show(app);
        await Ui.Until(() => app.Main.Backup.Backups.Any(row => row.Name == "Game 1"));
        await Ui.Idle();
        Assert.All(Directory.GetFiles(app.Made("Backups")), file => Assert.StartsWith("Game 1.", Path.GetFileName(file), StringComparison.Ordinal));
        Assert.Equal("Insert a PS2 disc", app.Main.Backup.Status.Headline);
    });

    private static Task Done(Action what)
    {
        what();
        return Task.CompletedTask;
    }

    private static void Show(TestApp app) => app.Main.SelectedPage = app.Main.Pages.Single(page => page.Content == app.Main.Backup);

    private static async Task Checked(TestApp app)
    {
        await Ui.Until(() => app.Main.Backup.Backups.All(row => row.Result != DiscBackupResult.NotCheckedYet));
        await Ui.Idle();
    }

    private static async Task BackUp(TestApp app, string id)
    {
        await PutIn(app, id);
        app.Main.Backup.BackUpCommand.Execute(null);
        await BackupTests.Ended(app);
    }

    private static async Task PutIn(TestApp app, string id)
    {
        app.Discs.Put(TestApp.Disc(id, Sectors));
        await Ui.Until(() => !(bool)Private.Get(app.Main.Backup, "_looking")!);
        await BackupTests.Look(app);
    }
}
