using System.Text;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Setup;

namespace Loadout.App;

// A page whose read is no longer of the partition OPL uses: after a change whose end Loadout didn't see it shows none, on every tab, and after a change
// that something else made no page writes. And what a message about OPL's partition offers works there too.
public sealed partial class OplTests
{
    private const string OplSettings = "remember_last=0\r\ndefault_device=1\r\nhdd_mode=2\r\napp_mode=2\r\n";
    private const string Elsewhere = "OPL switched to another partition since this was read. Connect again.";
    private const string ACard = "SLUS_200.01_0";

    // The network goes at that command, once when holds, and each time it is asked for until it is put back.
    private static void Unplug(FakeLoadoutBay ps2, uint at, Func<bool>? when = null) => ps2.BeforeCommand = command =>
    {
        if (command == at && when?.Invoke() != false)
        {
            throw new IOException("The cable is out.");
        }
    };

    // The connection goes during the copy, and the PS2 goes on to its end by itself.
    private static async Task LostInTheCopyAsync(TestApp app, FakeLoadoutBay ps2)
    {
        var tab = app.Main.Setup.Files;
        ps2.OplStepsPerStatus = 0;
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplJobRuns && app.Main.Setup.ShownStatus.Kind == StatusKind.Busy);
        Unplug(ps2, BayWire.CommandOplStatus);
        await Ui.Until(() => !tab.JobRuns);
        await QuietAsync(app);
        Assert.Equal("The connection to the PS2 was lost", app.Main.Setup.ShownStatus.Headline);
        ps2.BeforeCommand = null;
        ps2.StepOplJob(100_000);
        Assert.Equal("+OPL2", ps2.OplPartitionName);
    }

    // The page's own read fails after another page's Connect said that OPL's change is over.
    private static async Task WithoutAReadAsync(TestApp app, FakeLoadoutBay ps2, string host)
    {
        Unplug(ps2, BayWire.CommandConsoleInfo);
        app.Main.Setup.OplChanged(ListedPs2.Of(host, app.Main.Setup.Snapshot!.Info));
        await Ui.Until(() => app.Main.Setup.Files.HasCard);
        await QuietAsync(app);
        ps2.BeforeCommand = null;
    }

    private static CardItem? OplsCard(TestApp app) =>
        app.Main.Setup.MemoryCards.Rows.OfType<CardItem>().FirstOrDefault(card => card.Kind == CardItemKind.OplOnHdd && card.Read is { Saves.Count: > 0 });

    // Not by this Loadout, and with no word to it: OPL uses +OPL2, which has the same files.
    private static void MovedBySomethingElse(FakeLoadoutBay ps2)
    {
        foreach (var (path, bytes) in ps2.PathFiles.Where(file => file.Key.StartsWith("hdd0:+OPL/", StringComparison.Ordinal)).ToList())
        {
            ps2.PathFiles["hdd0:+OPL2" + path["hdd0:+OPL".Length..]] = [.. bytes];
        }

        ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL2\r\n");
    }

    // What stands in both partitions and in OPL's folders, byte for byte.
    private static List<string> InOpls(FakeLoadoutBay ps2) =>
    [
        .. ps2.PathFiles.Where(file => file.Key.StartsWith("hdd0:+OPL", StringComparison.Ordinal)).Select(file => file.Key + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Value)))
            .Concat(ps2.Files.Select(file => file.Key.Folder + "/" + file.Key.Name + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Value))))
            .Order(StringComparer.Ordinal),
    ];

    // ---- A change whose end Loadout didn't see ----

    // The page's read is of the partition OPL left: OPL's settings, the start-up menu and the memory cards go with it, as the files do. Each says to connect,
    // and then shows the partition OPL uses.
    [Fact]
    public Task AfterALostChangeNoTabGoesOnWithTheOldRead() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = Encoding.ASCII.GetBytes(OplSettings);
        ps2.PathFiles["hdd0:+OPL/VMC/" + ACard + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, Confirm = _ => true };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsCardsTab = true;
        await Ui.Until(() => OplsCard(app) is not null);
        await LostInTheCopyAsync(app, ps2);

        // What the change's news say stays; every tab asks to connect, with nothing of OPL's to save, change or delete.
        Assert.Contains("onnect again", setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("shows what Loadout read at", setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal((false, null, true), (setup.HasRead, setup.Snapshot, setup.ShowsConnectButtons));
        foreach (var tab in Enumerable.Range(0, 4))
        {
            setup.Tab = tab;
            await QuietAsync(app);
            Assert.Null(OplsCard(app));
            Assert.Equal((FilesTexts.NotConnectedCard().Headline, false), (setup.Files.CardTitle, setup.Files.ShowsPlaces));
        }

        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.HasRead);
        setup.ShowsCardsTab = true;
        await Ui.Until(() => OplsCard(app) is not null);
        await QuietAsync(app);
        Assert.Equal("+OPL2", setup.Snapshot!.Info.OplPartition);
    });

    // The same where the page read by itself, after another page's Connect; what a person changed on a tab and didn't save outlives it.
    [Fact]
    public Task AReadOfThePagesOwnThatFailsLeavesNoOldOne() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = Encoding.ASCII.GetBytes(OplSettings);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var setup = app.Main.Setup;
        await FilesAsync(app);
        setup.Tab = 0;
        await QuietAsync(app);
        var opl = (OplTabViewModel)setup.OplTab!;
        opl.RememberLast = true;
        Assert.True(setup.HasUnsavedEdits);

        await WithoutAReadAsync(app, ps2, host);

        Assert.Equal((false, true, "Not connected"), (setup.HasRead, setup.HasUnsavedEdits, setup.ShownStatus.Headline));
        ps2.Commands.Clear();
        opl.SaveCommand.Execute(null);
        await QuietAsync(app);
        Assert.Empty(ps2.Commands);

        // Connect has no read to make again, so it asks nothing and drops nothing.
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.HasRead);
        await QuietAsync(app);
        Assert.Equal((true, true), (setup.HasUnsavedEdits, opl.RememberLast));
        Assert.DoesNotContain(app.Questions, question => question.Title.Contains("again", StringComparison.Ordinal));
    });

    // ---- A change that something else made ----

    // Every page was read before; none writes into the partition OPL left, nor by its folders into the one it uses, and each says that nothing was done.
    [Theory]
    [InlineData("OPL's settings", "OPL's settings weren't saved")]
    [InlineData("Delete a save", " wasn't changed")]
    [InlineData("Delete the card", " wasn't deleted")]
    [InlineData("A game's modes", "Couldn't save the changes to ")]
    [InlineData("Modes of several games", "No game was changed")]
    [InlineData("Give memory cards", "No memory card was given")]
    [InlineData("Give memory cards, behind its question", "No memory card was given")]
    [InlineData("Artwork", "Artwork wasn't sent")]
    [InlineData("A picture", "Your background isn't on the PS2 yet")]
    [InlineData("A picture taken away", "Your background is gone from this PC")]
    [InlineData("Loadout Bay", "Loadout Bay wasn't put on the hard disk")]
    [InlineData("Remove an app", "wLaunchELF wasn't removed")]
    [InlineData("Files", "Nothing was deleted")]
    public Task NoPageWritesWhereOplNoLongerIs(string way, string says) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = Encoding.ASCII.GetBytes(OplSettings);
        ps2.PathFiles["hdd0:+OPL/VMC/" + ACard + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        ps2.PathFiles["hdd0:+OPL/ART/a.png"] = [1, 2, 3];
        ps2.PathFolders.UnionWith(["hdd0:+OPL/APPS", "hdd0:+OPL/APPS/wLaunchELF", "hdd0:+OPL2/APPS", "hdd0:+OPL2/APPS/wLaunchELF"]);
        ps2.PathFiles["hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF"] = AppFixtures.Elf(3000, 4);
        ps2.PathFiles["hdd0:+OPL/APPS/wLaunchELF/title.cfg"] = Encoding.ASCII.GetBytes("title=wLaunchELF\nboot=BOOT.ELF\n");
        var behind = way.EndsWith("question", StringComparison.Ordinal);
        Action elsewhere = () => { };
        using var app = new TestApp(before => Ps2Tests.At(before, host))
        {
            Answer = Yes, Confirm = _ => true, Choose = _ =>
            {
                if (behind)
                {
                    elsewhere();
                }

                return 0;
            },
        };
        var (setup, games, art, apps) = (app.Main.Setup, app.Main.Installed, app.Main.Artwork, app.Main.Apps);
        app.BundledBay = AppFixtures.Elf(70_000, 7);
        OwnPicturePageTests.Cached(app);
        await ShowAsync(app, "Installed Games");
        await ShowAsync(app, "Apps");
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        var before = new List<string>();
        void Elsewhere()
        {
            MovedBySomethingElse(ps2);
            before = InOpls(ps2);
        }

        elsewhere = Elsewhere;
        PageStatus status;
        switch (way)
        {
            case "OPL's settings":
                setup.Tab = 0;
                await QuietAsync(app);
                var opl = (OplTabViewModel)setup.OplTab!;
                opl.RememberLast = true;
                Elsewhere();
                opl.SaveCommand.Execute(null);
                await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Detail.Contains("another partition", StringComparison.Ordinal));
                await QuietAsync(app);
                status = setup.ShownStatus;
                Assert.True(setup.HasUnsavedEdits);
                break;
            case "Delete a save" or "Delete the card":
                setup.ShowsCardsTab = true;
                await Ui.Until(() => OplsCard(app) is not null);
                var cards = setup.MemoryCards;
                cards.SelectedRow = OplsCard(app);
                await Ui.Until(() => cards.Saves.Count > 0);
                await QuietAsync(app);
                cards.SelectSaves([cards.Saves[0]]);
                Elsewhere();
                (way == "Delete a save" ? cards.DeleteItem : cards.CardMenu.Single(item => item.Command == CardCommand.DeleteCard)).Run.Execute(null);
                await Ui.Until(() => !cards.JobRuns && setup.ShownStatus.Headline.Contains("wasn't", StringComparison.Ordinal));
                await QuietAsync(app);
                status = setup.ShownStatus;
                break;
            case "A game's modes":
                app.Main.SelectedPage = app.Main.Pages[0];
                games.SelectedGame = games.Games[0];
                games.SetSelection([games.Games[0]]);
                await Ui.Until(() => games.CanConnect && games.CanEditSettings);
                await QuietAsync(app);
                games.EditorDma = 2;
                Elsewhere();
                games.SaveEditCommand.Execute(null);
                await Ui.Until(() => games.CanConnect && games.Status.Kind != StatusKind.Busy);
                status = games.Status;
                break;
            case "Modes of several games" or "Give memory cards" or "Give memory cards, behind its question":
                app.Main.SelectedPage = app.Main.Pages[0];
                games.SetSelection([.. games.Games]);
                games.Several.CompatibilityModes[2].IsSet = true;
                if (!behind)
                {
                    Elsewhere();
                }

                (way.StartsWith("Give", StringComparison.Ordinal) ? games.GiveCardsCommand : games.Several.SaveCommand).Execute(null);
                await Ui.Until(() => games.CanConnect && games.Status.Kind != StatusKind.Busy && before.Count > 0);
                status = games.Status;
                Assert.True(games.Several.IsDirty);
                break;
            case "Artwork" or "A picture" or "A picture taken away":
                app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == art);
                await QuietAsync(app);
                if (way == "A picture taken away")
                {
                    art.ShowPicture = OwnPicturePageTests.Uses(app, OplArtKind.Background);
                    await art.ChangePictureAsync(OwnPicturePageTests.Row(art, 1), null);
                    Assert.Equal(StatusKind.Ok, art.Status.Kind);
                }

                Elsewhere();
                if (way == "Artwork")
                {
                    art.SendCommand.Execute(null);
                    await Ui.Until(() => art.IsIdle && art.Status.Kind != StatusKind.Busy);
                }
                else
                {
                    art.ShowPicture = way == "A picture" ? OwnPicturePageTests.Uses(app, OplArtKind.Background) : OwnPicturePageTests.TakesAway(OplArtKind.Background);
                    await art.ChangePictureAsync(OwnPicturePageTests.Row(art, 1), null);
                }

                status = art.Status;
                break;
            case "Loadout Bay" or "Remove an app":
                app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
                await QuietAsync(app);
                apps.SelectedApp = apps.Apps.Single(row => row.View.App?.Title == "wLaunchELF");
                Elsewhere();
                if (way == "Remove an app")
                {
                    apps.RemoveCommand.Execute(null);
                }
                else
                {
                    apps.PutBayOnDiskCommand.Execute(null);
                }

                await Ui.Until(() => !apps.IsBusy && apps.Status.Detail.Contains("another partition", StringComparison.Ordinal));
                await QuietAsync(app);
                status = apps.Status;
                break;
            default:
                setup.Files.Open(setup.Files.Files.Single(row => row.Name == "ART"));
                await Ui.Until(() => setup.Files.Files.Any(row => row.Name == "a.png"));
                await QuietAsync(app);
                setup.Files.Select(["a.png"]);
                Elsewhere();
                setup.Files.RunKey(FileCommand.Delete);
                await Ui.Until(() => !setup.Files.JobRuns && setup.ShownStatus.Headline.StartsWith("Nothing", StringComparison.Ordinal));
                await QuietAsync(app);
                status = setup.ShownStatus;
                break;
        }

        Assert.Contains(says, status.Headline, StringComparison.Ordinal);
        Assert.Contains(
            way switch
            {
                "Artwork" => FilesTexts.OplElsewhereOnGames,
                "A picture" => "OPL switched to another partition since the games were read, so it wasn't sent. It's kept on this PC. Connect again on Installed Games.",
                "A picture taken away" => "OPL switched to another partition since the games were read, so nothing on the PS2 was changed. Connect again on Installed Games.",
                _ => OplTests.Elsewhere,
            },
            status.Detail,
            StringComparison.Ordinal);
        Assert.Contains(status.Kind, new[] { StatusKind.Warn, StatusKind.Error });
        Assert.Equal(before, InOpls(ps2));

        // Not for want of room, so none leads to a bigger partition.
        Assert.Equal((null, false), (status.Opl, status.Link == Bigger));
    });

    // Loadout's own move is no news to it: until Installed Games has its list again, the artwork goes where OPL is now, asked for on any page.
    [Fact]
    public Task ArtworkGoesOnAfterLoadoutsOwnMove() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, Confirm = _ => true };
        OwnPicturePageTests.Cached(app);
        await ShowAsync(app, "Installed Games");
        Assert.Equal("+OPL", app.Main.Installed.Listed!.OplPartition);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        app.Main.Setup.Files.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal(("+OPL2", "+OPL"), (app.Main.Setup.Snapshot!.Info.OplPartition, app.Main.Installed.ReadInfo!.OplPartition));
        Assert.Equal((host, null), (app.Main.Installed.Listed!.Host, app.Main.Installed.Listed.OplPartition));

        var art = app.Main.Artwork;
        art.SendCommand.Execute(null);
        await Ui.Until(() => art.IsIdle && art.Status.Kind != StatusKind.Busy);

        Assert.Equal((StatusKind.Ok, true), (art.Status.Kind, ps2.Files.Count > 0));

        // One's own picture too, and one taken away.
        art.ShowPicture = OwnPicturePageTests.Uses(app, OplArtKind.Background);
        await art.ChangePictureAsync(OwnPicturePageTests.Row(art, 1), null);
        Assert.Equal("Background sent for One", art.Status.Headline);
        art.ShowPicture = OwnPicturePageTests.TakesAway(OplArtKind.Background);
        await art.ChangePictureAsync(OwnPicturePageTests.Row(art, 1), null);
        Assert.Equal("Your background is gone", art.Status.Headline);

        // The list read again says it once more.
        await ShowAsync(app, "Installed Games");
        await Ui.Until(() => app.Main.Installed.Listed!.OplPartition == "+OPL2");
    });

    // The window for a picture was opened while the change ran, and Use it pressed once that was done: by then the list says no more which partition OPL uses.
    [Fact]
    public Task APictureChosenDuringLoadoutsOwnMoveGoesWhereOplIs() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, Confirm = _ => true };
        OwnPicturePageTests.Cached(app);
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        app.Main.Setup.Files.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplJobRuns && app.Main.Setup.ShownStatus.Kind == StatusKind.Busy);
        var art = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == art);
        await Ui.Idle();

        art.ShowPicture = window =>
        {
            ps2.StepOplJob(100_000);
            Ui.BehindAQuestion(() => app.Main.Installed.Listed!.OplPartition is null && app.Main.BayTurn.Holder is null);
            OwnPicturePageTests.Uses(app, OplArtKind.Background)(window);
        };
        await art.ChangePictureAsync(OwnPicturePageTests.Row(art, 1), null);

        Assert.Equal(("+OPL2", "Background sent for One"), (ps2.OplPartitionName, art.Status.Headline));
    });

    // ---- What a message offers, where the tab has no read ----

    // The network goes in the last seconds, right after OPL was switched, and is back a moment later: Finish connects, and changes the menu.
    [Fact]
    public Task FinishBesideTheNewsConnectsFirst() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        Unplug(ps2, BayWire.CommandConsoleInfo, () => !ps2.OplJobRuns && ps2.OplRequests.Count > 0);
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplRequests.Count > 0 && !tab.JobRuns);
        await QuietAsync(app);
        ps2.BeforeCommand = null;
        var status = setup.ShownStatus;
        Assert.Equal(("Finish", false), (status.Link, setup.HasRead));
        Assert.DoesNotContain("hdd0:+OPL2:", Menu(ps2), StringComparison.Ordinal);

        app.Main.FollowFiles(status.Files!, second: false);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);

        Assert.Equal((StatusKind.Ok, "+OPL2", false), (setup.ShownStatus.Kind, setup.Snapshot!.Info.OplPartition, tab.HasBar));
    });

    // The same for the button of the message at the tab's top: Finish, Try again…, and the switch, each on a page whose own read failed since.
    [Theory]
    [InlineData("Finish")]
    [InlineData("Try again…")]
    [InlineData("Switch OPL to +OPL2…")]
    public Task TheMessagesButtonConnectsFirst(string label) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        if (label == "Try again…")
        {
            ps2.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo);
        }

        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        if (label.StartsWith("Switch", StringComparison.Ordinal))
        {
            ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = label == "Finish" ? Yes : _ => null };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        await WithoutAReadAsync(app, ps2, host);
        Assert.Equal((false, true, label), (app.Main.Setup.HasRead, tab.BarButtons[0].IsEnabled, tab.BarButtons[0].Label));

        tab.BarButtons[0].Run.Execute(null);
        if (label == "Finish")
        {
            await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
            await QuietAsync(app);
            Assert.Empty(Asked(app));
            return;
        }

        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal(label == "Try again…" ? "Change OPL's partition size?" : "Switch OPL to +OPL2?", Assert.Single(Asked(app)));
    });

    // The offer to remove the old partition too: it asks, once the page has connected.
    [Fact]
    public Task TheOfferConnectsFirst() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        tab.BarButtons.Single().Run.Execute(null);
        await QuietAsync(app);
        await WithoutAReadAsync(app, ps2, host);
        Assert.Equal((false, 2), (app.Main.Setup.HasRead, tab.BarButtons.Count));

        tab.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.StartsWith("Remove ", Assert.Single(Asked(app)), StringComparison.Ordinal);
        Assert.Contains(ps2.Partitions!, partition => partition.Name == "+OPL");
    });

    // Another PS2 answers by then, which is asked about and shown: nothing of the message's is asked or done there, and nothing of it is said there.
    [Fact]
    public Task AMessagesButtonDoesNothingToAnotherPs2() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var other = Moved(out var there, there: false);
        foreach (var each in new[] { (ps2, host), (other, there) })
        {
            WithMenu(each.Item1);
            await MoveAsync(each.Item1, each.Item2);
            each.Item1.StepOplJob(100_000);
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, AskText = TestApp.AddsIt };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await WithoutAReadAsync(app, ps2, host);
        app.Main.Settings.Host = there;

        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => setup.HasRead);
        await Task.Delay(300);
        await QuietAsync(app);

        Assert.Equal((there, KeyOf(other)), (setup.Snapshot!.Host, app.Main.Ps2s.PickedKey));
        Assert.DoesNotContain("message was about", setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.All(new[] { ps2, other }, each => Assert.DoesNotContain("hdd0:+OPL2:", Menu(each), StringComparison.Ordinal));
        Assert.Empty(Asked(app));
    });

    // The switch back didn't come about on the PS2: Try again… asks about the switch, and never about a size.
    [Fact]
    public Task TryAgainAfterASwitchAsksAboutTheSwitch() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);
        ps2.FailOplStep(OplMoveStep.Switch, BayWire.StatusIo);
        tab.MenuOf(Row(app, "+OPL")).Single(item => item.Command == FileCommand.SwitchOpl).Run.Execute(null);
        await Ui.Until(() => Asked(app).Count == 1);
        await QuietAsync(app);
        var status = app.Main.Setup.ShownStatus;
        Assert.Equal(("Try again…", "+OPL2"), (status.Link, ps2.OplPartitionName));

        app.Main.FollowFiles(status.Files!, second: false);
        await Ui.Until(() => Asked(app).Count == 2);
        await QuietAsync(app);

        Assert.Equal(["Switch OPL back to +OPL?", "Switch OPL back to +OPL?"], Asked(app));
    });

    // ---- The ways out beside a refusal ----

    // Another Loadout began a change since this tab read the PS2: Change size… says so, with the way to it.
    [Fact]
    public Task ShowItsProgressBesideARefusalShowsIt() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        await MoveAsync(ps2, host);
        tab.HeaderLinkCommand.Execute(null);
        await QuietAsync(app);
        var status = setup.ShownStatus;
        Assert.Equal((Watch, true), (status.Link, status.Files is not null));

        app.Main.FollowFiles(status.Files!, second: false);
        await Ui.Until(() => tab.JobRuns);
        ps2.OplStepsPerStatus = 1000;
        await QuietAsync(app);

        // How it ended, with what it left to do.
        Assert.Equal(("+OPL2", "Finish"), (setup.Snapshot!.Info.OplPartition, setup.ShownStatus.Link));
    });

    // OPL's setting got lost since the tab read the PS2: the refusal has "Choose the partition…".
    [Fact]
    public Task ChooseThePartitionBesideARefusalAsks() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        Lose(ps2);
        app.Main.Setup.Files.HeaderLinkCommand.Execute(null);
        await QuietAsync(app);
        var status = app.Main.Setup.ShownStatus;
        Assert.Equal((Choose, true), (status.Link, status.Files is not null));

        // One panel says it, with one button: the message under it, which says the same, waits.
        Assert.False(app.Main.Setup.Files.HasBar);

        app.Main.FollowFiles(status.Files!, second: false);
        await Ui.Until(() => Asked(app).Contains("Which partition has OPL's files?"));
        await QuietAsync(app);
    });

    // PS2 Setup shows one PS2, Settings has another's address by now, where a change runs: the link shows that one's, from another page and from PS2 Setup's
    // own Connect, and that PS2 is shown at its end. What was changed for the first and not saved keeps the page from showing another.
    [Theory]
    [InlineData("Installed Games", false)]
    [InlineData("PS2 Setup", false)]
    [InlineData("PS2 Setup", true)]
    public Task TheProgressShownIsOfThePs2ThatSaidIt(string page, bool unsaved) => Ui.Run(async () =>
    {
        using var first = Moved(out var one, there: false);
        using var second = Moved(out var two, there: false);
        first.PathFiles["hdd0:+OPL/conf_opl.cfg"] = Encoding.ASCII.GetBytes(OplSettings);
        WithMenu(second);
        second.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, one)) { Answer = Yes, Confirm = _ => true, AskText = TestApp.AddsIt };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        if (unsaved)
        {
            setup.Tab = 0;
            await QuietAsync(app);
            ((OplTabViewModel)setup.OplTab!).RememberLast = true;
        }

        await MoveAsync(second, two);
        app.Main.Settings.Host = two;
        await Ui.Idle();
        if (page == "PS2 Setup")
        {
            setup.ConnectCommand.Execute(null);
        }
        else
        {
            app.Main.SelectedPage = app.Main.Pages[0];
            await QuietAsync(app);
            app.Main.Installed.ConnectCommand.Execute(null);
        }

        await Ui.Until(() => Shown(app, page).Headline == "The PS2 is changing OPL's partition");
        await QuietAsync(app);
        Assert.Equal((Watch, one), (Shown(app, page).Link, setup.Snapshot!.Host));
        first.Commands.Clear();
        second.Commands.Clear();

        app.Main.FollowLink(Watch);
        await Ui.Until(() => second.Commands.Contains(BayWire.CommandOplStatus));
        second.OplStepsPerStatus = 1000;
        await QuietAsync(app);

        Assert.DoesNotContain(BayWire.CommandOplStatus, first.Commands);
        Assert.Equal("+OPL2", second.OplPartitionName);
        Assert.Equal((unsaved ? null : two, unsaved), (setup.Snapshot?.Host, setup.HasUnsavedEdits));
    });

    // ---- Closing Loadout ----

    // Nothing is lost by it, so its button is no danger's; every other job's stays red. Enter never closes.
    [Fact]
    public void ClosingIsNoDangerWhereNothingIsLost()
    {
        var goesOn = MainViewModel.ToQuestion(new ClosingWords("Close?", "It goes on.") { Close = "_Close Loadout", LosesNothing = true });
        Assert.Equal((false, QuestionKind.Question, true, "_Close Loadout", "_Keep Loadout open"), (goesOn.Destructive, goesOn.Kind, goesOn.CancelIsDefault, goesOn.ConfirmLabel, goesOn.CancelLabel));
        var stops = MainViewModel.ToQuestion(new ClosingWords("Close?", "It stops."));
        Assert.Equal((true, QuestionKind.Warn, true, "_Close anyway"), (stops.Destructive, stops.Kind, stops.CancelIsDefault, stops.ConfirmLabel));
    }
}
