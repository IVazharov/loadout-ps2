using System.Text;
using System.Windows.Controls;
using Loadout.Apps;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>What stands beside the whole move.</summary>
public sealed partial class OplTests
{
    private const string TooFull = "Loadout Bay wasn't updated";

    // As the PS2 in the emulator has it: network games on, its own address by DHCP, and the PC's by its address.
    private static void WithNetworkGames(FakeLoadoutBay ps2, bool dhcp, bool byName)
    {
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = Encoding.ASCII.GetBytes("usb_mode=1\r\nhdd_mode=2\r\neth_mode=1\r\napp_mode=1\r\ndefault_device=5\r\n");
        ps2.PathFiles["hdd0:+OPL/conf_network.cfg"] = Encoding.ASCII.GetBytes(
            "ps2_ip_use_dhcp=" + (dhcp ? 1 : 0) + "\r\nps2_ip_addr=192.168.1.10\r\nps2_netmask=255.255.255.0\r\nps2_gateway=192.168.1.1\r\nps2_dns=192.168.1.1\r\n"
            + "smb_share_use_nbns=" + (byName ? 1 : 0) + "\r\nsmb_share_nb_addr=MYPC\r\nsmb_ip=192.168.1.2\r\nsmb_port=445\r\nsmb_share=PS2\r\nsmb_user=\r\nsmb_pass=\r\n");
    }

    // Nobody typed anything. The address boxes of OPL's settings lose their form as another tab takes their place, or as the page has no read for a while: that is
    // no box a person left half empty, so nothing waits to be saved or undone, and the size can be changed.
    [Theory]
    [InlineData("before the Connect", true, false)]
    [InlineData("before the Connect", false, false)]
    [InlineData("before the Connect", false, true)]
    [InlineData("after the Connect", true, false)]
    [InlineData("through a second Connect", true, false)]
    [InlineData("never", true, false)]
    public Task ABoxNobodyTypedInHoldsNothingUp(string shown, bool dhcp, bool byName) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        WithNetworkGames(ps2, dhcp, byName);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        var opl = (OplTabViewModel)setup.OplTab!;
        if (shown == "never")
        {
            setup.ShowsFilesTab = true;
        }

        using var view = new PageView(setup, app.Main);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == setup);
        if (shown == "after the Connect")
        {
            setup.ShowsFilesTab = true;
            view.LayOut();
        }

        await Ps2Tests.Connect(app);
        await Ui.Until(() => setup.Snapshot is not null);
        await QuietAsync(app);
        if (shown == "after the Connect")
        {
            // The Start-up menu tab too, which has its own changes to save.
            setup.ShowsMenuTab = true;
            view.LayOut();
            setup.ShowsOplTab = true;
        }

        view.LayOut();
        if (shown == "through a second Connect")
        {
            setup.ConnectCommand.Execute(null);
            view.LayOut();
            await Ui.Until(() => setup.IsIdle);
            await QuietAsync(app);
            view.LayOut();
        }

        setup.ShowsFilesTab = true;
        view.LayOut();
        await QuietAsync(app);
        await OpenAsync(app, "+OPL");
        view.LayOut();

        Assert.Equal((false, false), (opl.CanUndo, opl.BarLineIsWarning));
        Assert.Equal((false, false, null, null), (setup.OplTabHasChanges, setup.HasUnsavedEdits, setup.LeaveQuestion(), setup.CloseQuestion()));
        Assert.True(tab.HeaderLinkIsOn);
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0 || setup.ShownStatus.Kind == StatusKind.Warn);
        await QuietAsync(app);
        Assert.Equal("Change OPL's partition size?", Assert.Single(Asked(app)));

        // Back on that tab the boxes show what the PS2 has.
        setup.ShowsOplTab = true;
        view.LayOut();
        Assert.False(opl.CanUndo);
        if (!byName)
        {
            Assert.Equal("192.168.1.2", Shown(view, "SMB server's address"));
        }
    });

    // One that a person did leave half empty keeps Save off, with its line. It isn't kept for another tab, which shows the PS2's again as they come back: nothing
    // waits for it there.
    [Fact]
    public Task ABoxLeftHalfEmptyWaitsOnItsOwnTab() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        WithNetworkGames(ps2, dhcp: true, byName: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        var opl = (OplTabViewModel)setup.OplTab!;
        await ShowAsync(app, "PS2 Setup");
        using var view = new PageView(setup, app.Main);
        view.LayOut();
        var panel = view.All<OplSettingsPanel>().Single();
        void Hears(System.Windows.RoutedEvent of) => panel.RaiseEvent(new System.Windows.RoutedEventArgs(of, panel));
        void LeavesOneEmpty()
        {
            view.Named<TextBox>("SMB server's address, part 4 of 4").Text = string.Empty;
            view.LayOut();
            Assert.True(opl.CanUndo);
        }

        // By the panel as it goes, whatever became of what its boxes are bound to.
        Hears(System.Windows.FrameworkElement.LoadedEvent);
        LeavesOneEmpty();
        Hears(System.Windows.FrameworkElement.UnloadedEvent);
        Assert.Equal((false, "192.168.1.2"), (opl.CanUndo, Shown(view, "SMB server's address")));

        // And by the boxes.
        LeavesOneEmpty();
        opl.RememberLast = !opl.RememberLast;
        view.LayOut();
        Assert.Equal((true, false, "Type four numbers, such as 192.168.0.10."), (opl.CanUndo, opl.CanSave, opl.BarLine));

        opl.RememberLast = !opl.RememberLast;
        setup.ShowsFilesTab = true;
        view.LayOut();
        await QuietAsync(app);
        await OpenAsync(app, "+OPL");
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0 || setup.ShownStatus.Kind == StatusKind.Warn);
        await QuietAsync(app);
        Assert.Equal("Change OPL's partition size?", Assert.Single(Asked(app)));

        setup.ShowsOplTab = true;
        view.LayOut();
        Assert.Equal(("192.168.1.2", false), (Shown(view, "SMB server's address"), opl.CanUndo));
    });

    private static string Shown(PageView view, string box) => string.Join('.', view.All<AddressEditor>().Single(each => each.PartsName == box).Children.OfType<TextBox>().Select(part => part.Text));

    // ---- Update Loadout Bay without room ----

    // The page whose button it was says what became of the update, as Installed Games does, and leads the same way; the way back is to that page.
    [Theory]
    [InlineData("Apps", "0.11.2")]
    [InlineData("PS2 Setup", "0.11.2")]
    [InlineData("PS2 Setup", "0.12.0-dev.335")]
    public Task TheUpdateThatHadNoRoomIsSaidWhereItWasPressed(string page, string version) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2, version);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Answer = OnlyBigger(() => null), Confirm = _ => true };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);
        Assert.Equal((version == "0.11.2", version), (page == "Apps" ? apps.NeedsNewerBay : setup.NeedsNewerBay, ps2.Version));

        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => app.Main.Installed.Status.Headline == TooFull);
        await Ui.Until(() => !setup.ShowsUpdating);
        await QuietAsync(app);

        var (there, here) = (app.Main.Installed.Status, Shown(app, page));
        Assert.Equal((StatusKind.Warn, TooFull, Bigger), (there.Kind, there.Headline, there.Link));
        Assert.Equal((there.Kind, there.Headline, there.Detail, there.Link, true), (here.Kind, here.Headline, here.Detail, here.Link, here.Opl?.StartsBay));
        Assert.Equal((version != "0.11.2", page == "PS2 Setup" && version == "0.11.2"), (setup.HasRead, setup.NeedsNewerBay));

        // Cancel leads back there. The new one runs, from memory, so the page is no more of the old one.
        await FollowAsync(app, here);
        Assert.Same(content, Page(app));
        Assert.NotEqual(TooFull, Shown(app, page).Headline);
        Assert.Equal((ProductInfo.Version, true), (ps2.Version, page == "Apps" ? apps.ShowsList : setup.HasRead));
    });

    // The new one runs, from memory, and the old one stays on the hard disk: Apps goes by the file there, never "Up to date", and its Save it… says there is
    // no room, the old one's room not counted as free, as the new file is written whole beside it; with room it is saved, and all is up to date.
    [Fact]
    public Task AppsSaysTheOldLoadoutBayIsStillSavedAndSavesTheNewOne() => Ui.Run(async () =>
    {
        using var ps2 = WithOldBaySaved(out var host);
        byte[] elf = [.. FakeLoadoutBay.BayElf(ProductInfo.Version), .. new byte[300_000]];
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = elf, Answer = OnlyBigger(() => null), Confirm = _ => true };
        var apps = await RunUnsavedAsync(app);
        Assert.Equal((ProductInfo.Version, true), (ps2.Version, apps.ShowsList));

        var row = apps.Apps[0];
        Assert.Equal(("0.11.2", ProductInfo.Version, false, true, false), (row.Version, row.Latest, row.LatestMuted, row.OffersPutOnDisk, row.OffersBayUpdate));
        Assert.StartsWith(ProductInfo.Version + " runs now; 0.11.2 is saved on the PS2's hard disk. ", row.View.Details, StringComparison.Ordinal);

        // The old one's own room isn't free: the new one is written whole beside it.
        IsFull(ps2, 300_000);
        apps.RefreshCommand.Execute(null);
        await QuietAsync(app);
        apps.PutBayOnDiskCommand.Execute(null);
        await QuietAsync(app);
        Assert.Equal((StatusKind.Error, "Loadout Bay doesn't fit", Bigger), (apps.Status.Kind, apps.Status.Headline, apps.Status.Link));

        IsFull(ps2, 60_000_000);
        apps.RefreshCommand.Execute(null);
        await QuietAsync(app);
        apps.PutBayOnDiskCommand.Execute(null);
        await QuietAsync(app);
        Assert.Equal((StatusKind.Ok, "Loadout Bay " + ProductInfo.Version + " is saved on the PS2", "The PS2 starts it from now on."), (apps.Status.Kind, apps.Status.Headline, apps.Status.Detail));
        Assert.Equal("Save Loadout Bay " + ProductInfo.Version + " on the PS2?", app.Questions[^1].Title);
        Assert.Equal(elf, ps2.Files[(BayFolder.App, "loadout-bay.elf")]);
    });

    // Stopped while it sends, by Cancel or a lost connection: the old one is whole there, as the news says, with the button by its own name.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ASaveOfLoadoutBayThatStoppedLeavesTheOldOneWhole(bool cancel) => Ui.Run(async () =>
    {
        using var ps2 = WithOldBaySaved(out var host);
        byte[] elf = [.. FakeLoadoutBay.BayElf(ProductInfo.Version), .. new byte[900_000]];
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = elf, Answer = OnlyBigger(() => null), Confirm = _ => true };
        var apps = await RunUnsavedAsync(app);
        IsFull(ps2, 60_000_000);
        apps.RefreshCommand.Execute(null);
        await QuietAsync(app);
        var old = ps2.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"];

        using var held = new ManualResetEventSlim();
        var sends = false;
        ps2.BeforeCommand = command =>
        {
            if (command != BayWire.CommandFileWrite)
            {
                return;
            }

            sends = true;
            if (cancel)
            {
                held.Wait(TimeSpan.FromSeconds(3));
            }
            else
            {
                ps2.DropConnection();
            }
        };
        apps.PutBayOnDiskCommand.Execute(null);
        Assert.Equal("Saving Loadout Bay on the PS2…", apps.Status.Headline);
        await Ui.Until(() => sends);
        if (cancel)
        {
            apps.CancelCommand.Execute(null);
        }

        await Ui.Until(() => apps.IsIdle);
        ps2.BeforeCommand = null;
        held.Set();
        await QuietAsync(app);
        Assert.Equal(
            (cancel ? StatusKind.Warn : StatusKind.Error, "Loadout Bay " + ProductInfo.Version + " wasn't saved on the PS2",
                (cancel ? "It was cancelled." : "The connection to Loadout Bay was lost.") + " The Loadout Bay saved there is whole and still starts. Save it on the PS2… tries again."),
            (apps.ShownStatus.Kind, apps.ShownStatus.Headline, apps.ShownStatus.Detail));
        Assert.Equal(("0.11.2", "Save it on the PS2…"), (apps.Apps[0].Version, apps.Apps[0].View.BayActionLabel));
        Assert.Same(old, ps2.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"]);
    });

    // An old Loadout Bay runs, the one saved on the hard disk, without room for a new one beside it.
    private static FakeLoadoutBay WithOldBaySaved(out string host)
    {
        var ps2 = Moved(out host, there: false);
        IsOld(ps2);
        ps2.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/title.cfg"] = System.Text.Encoding.ASCII.GetBytes(BayUpgrade.HardDiskTitleConfig);
        ps2.PathFiles["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"] = [.. FakeLoadoutBay.BayElf("0.11.2"), .. new byte[400_000]];
        return ps2;
    }

    // The new one is started from memory for "Make OPL's partition bigger…", which is cancelled: it runs, and the old one stays saved.
    private static async Task<AppsViewModel> RunUnsavedAsync(TestApp app)
    {
        var apps = app.Main.Apps;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
        await Ui.Idle();
        apps.RefreshCommand.Execute(null);
        await QuietAsync(app);
        apps.UpdateBayCommand.Execute(null);
        await Ui.Until(() => app.Main.Installed.Status.Headline == TooFull);
        await QuietAsync(app);
        await FollowAsync(app, apps.ShownStatus);
        return apps;
    }

    // The way goes well, from the page itself or from another one whose link stands for the same: the page is of the new Loadout Bay then, with no link left that
    // makes another partition. Also where its own read after the update had to wait, and what became of that update was never told.
    [Theory]
    [InlineData("Apps", "Apps", false)]
    [InlineData("Apps", "Installed Games", false)]
    [InlineData("Apps", "Installed Games", true)]
    [InlineData("Apps", "PS2 Setup", false)]
    [InlineData("PS2 Setup", "PS2 Setup", false)]
    [InlineData("PS2 Setup", "Installed Games", true)]
    public Task OnceTheWayWentWellNoPageSaysItWasntUpdated(string page, string from, bool waits) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), Confirm = _ => true };
        var (apps, setup, games) = (app.Main.Apps, app.Main.Setup, app.Main.Installed);
        var content = Content(app, page);
        await UpdateWithoutRoomAsync(page);
        if (from != page && from != "Installed Games")
        {
            await UpdateWithoutRoomAsync(from);
        }

        Open(from);
        await QuietAsync(app);
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo && !ps2.OplJobRuns && ps2.OplRequests.Count > 0)
            {
                ps2.OplFreeBytes = 1900L << 20;
            }
        };
        await FollowAsync(app, Shown(app, from));
        Assert.Equal(("OPL's partition is 2 GB now", "+OPL2"), (setup.ShownStatus.Headline, setup.Snapshot?.Info.OplPartition));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(Content(app, from), Page(app));

        // The link there pressed once more, if there is one.
        Open(page);
        await QuietAsync(app);
        var (now, asked) = (Shown(app, page), Asked(app).Count);
        if (now.Opl is not null)
        {
            app.Main.Follow(now);
            await QuietAsync(app);
        }

        Assert.Equal((asked, false), (Asked(app).Count, ps2.Partitions!.Any(each => each.Name == "+OPL3")));
        Assert.NotEqual((StatusKind.Warn, TooFull), (now.Kind, now.Headline));
        Assert.Equal((string.Empty, true), (now.Opl is null ? string.Empty : now.Link, page == "Apps" ? apps.ShowsList : setup.HasRead));

        void Open(string which) => app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == Content(app, which));

        async Task UpdateWithoutRoomAsync(string on)
        {
            Open(on);
            await Ui.Idle();
            if (waits)
            {
                var menu = ps2.PathFiles[SetupScenes.FreeHdBootCnf];
                app.SetupCopies.Note(new PendingWrite(
                    host, SetupScenes.FreeHdBootCnf, menu.Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(menu)), DateTimeOffset.Now));
            }

            (on == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
            await QuietAsync(app);
            PageStatus? said = null;
            void Hears(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => said = games.Status.Headline == TooFull ? games.Status : said;
            games.PropertyChanged += Hears;
            (on == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
            if (waits)
            {
                Open("Installed Games");
            }

            await Ui.Until(() => said is not null);
            await QuietAsync(app);
            games.PropertyChanged -= Hears;
        }
    });

    // Room was made another way, as by deleting a memory card, and Installed Games' Connect updated Loadout Bay: the page says no more that it wasn't.
    [Theory]
    [InlineData("Apps")]
    [InlineData("PS2 Setup")]
    public Task OnceItIsUpdatedElsewhereNoPageSaysItWasnt(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Confirm = _ => true };
        var (apps, setup, games) = (app.Main.Apps, app.Main.Setup, app.Main.Installed);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);
        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => games.Status.Headline == TooFull);
        await QuietAsync(app);
        Assert.Equal(TooFull, Shown(app, page).Headline);

        IsFull(ps2, 1900L << 20);
        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => ps2.Version == ProductInfo.Version && games.CanConnect && games.IsConnected);
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await QuietAsync(app);
        Assert.NotEqual((TooFull, Bigger), (Shown(app, page).Headline, Shown(app, page).Link));
        Assert.True(page == "Apps" ? apps.ShowsList : setup.HasRead);
    });

    // The same for one that runs and wasn't saved; also where the page's read has to wait, as Loadout first looks whether a save of PS2 Setup was cut short.
    [Theory]
    [InlineData("Apps", false)]
    [InlineData("Apps", true)]
    [InlineData("PS2 Setup", false)]
    public Task AnUpdateThatWasntSavedIsSaidThereToo(string page, bool waits) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        IsFull(ps2, 100L << 20);
        ps2.ElfSaveStatus = BayWire.StatusIo;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Confirm = _ => true };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        if (waits)
        {
            var menu = ps2.PathFiles[SetupScenes.FreeHdBootCnf];
            app.SetupCopies.Note(new PendingWrite(
                host, SetupScenes.FreeHdBootCnf, menu.Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(menu)), DateTimeOffset.Now));
        }

        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);

        // What Installed Games says of it, before what was found of that save.
        var games = app.Main.Installed;
        PageStatus? said = null;
        games.PropertyChanged += (_, _) => said = games.Status.Headline.EndsWith("wasn't saved", StringComparison.Ordinal) ? games.Status : said;
        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => said is not null && games.CanConnect);
        await QuietAsync(app);
        await Ui.Until(() => page == "Apps" ? apps.ShowsList : setup.HasRead);
        await QuietAsync(app);
        var (there, here) = (said!, Shown(app, page));
        Assert.Equal((StatusKind.Warn, there.Headline, there.Detail), (here.Kind, here.Headline, here.Detail));

        // Gone with the next Connect there.
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);
        Assert.NotEqual(there.Headline, Shown(app, page).Headline);
    });

    // ---- The Files tab with an older Loadout Bay ----

    // Its own "Change size…" goes the way of the message: this Loadout's Loadout Bay from memory, then the question, of any size, and the new one saved in the new
    // partition. Nobody is sent to an update that has no room.
    [Fact]
    public Task AnOlderLoadoutBayDoesntKeepTheSizeAsItIs() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2, "0.12.0-dev.335");
        QuestionAnswer? answer = null;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Answer = _ => answer };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == setup);
        setup.ShowsFilesTab = true;
        setup.ConnectCommand.Execute(null);
        await QuietAsync(app);
        await OpenAsync(app, "+OPL");
        Assert.Equal(
            (true, "Loadout first starts its own Loadout Bay on the PS2, from memory, as the one there is too old for this. Then it shows the sizes that fit, before anything is changed."),
            (tab.HeaderLinkIsOn, tab.HeaderLinkTip));
        Assert.True(tab.MenuOf(Row(app, "+OPL")).Single(item => item.Command == FileCommand.ChangeOplSize).IsEnabled);

        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal((ProductInfo.Version, true, StatusKind.Ok), (ps2.Version, setup.HasRead, setup.ShownStatus.Kind));
        Assert.Equal("Change OPL's partition size?", Assert.Single(Asked(app)));

        // Now it can do it itself.
        answer = new QuestionAnswer(0, string.Empty);
        await OpenAsync(app, "+OPL");
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 1);
        await QuietAsync(app);
        Assert.Equal(("+OPL2", StatusKind.Ok, string.Empty), (setup.Snapshot!.Info.OplPartition, setup.ShownStatus.Kind, setup.ShownStatus.SecondLink));
        Assert.Equal(ProductInfo.Version, ps2.Version);
    });

    // ---- After "Leave it" ----

    // The menu starts the Loadout Bay in +OPL: a second item for the one in +OPL2 is not what is missing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnItemThatStartsTheOldOneCounts(bool there) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (apps, tab) = (app.Main.Apps, app.Main.Setup.Files);
        await FilesAsync(app);
        tab.BarButtons.Single(button => button.Label == "Leave it").Run.Execute(null);
        await QuietAsync(app);
        if (!there)
        {
            // Without its file such an item starts nothing.
            ps2.PathFiles.Remove("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        }

        await ShowAsync(app, "Apps");
        var bay = apps.Apps.Single(row => row.View.IsLoadoutBay).View;
        Assert.Equal(there ? (AppBayAction.None, "IN FREE HDBOOT'S MENU") : (AppBayAction.AddEntry, string.Empty), (bay.BayAction, bay.Chip));
        Assert.Equal(there, bay.Details.Contains("Free HDBoot's menu starts the one in +OPL, OPL's old partition", StringComparison.Ordinal));
    });


    // ---- A change that was cut ----

    // The PS2 goes off in the switch, starts again, and a Connect goes well: what the Files tab said of the lost start is over.
    [Theory]
    [InlineData("Installed Games")]
    [InlineData("PS2 Setup")]
    public Task AConnectEndsTheNewsThatLoadoutBayDidntStart(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        foreach (var news in new[] { FilesTexts.OplNotStarted("OPL's partition is 1 GB now"), FilesTexts.OplLost(TimeSpan.FromMinutes(1)) })
        {
            setup.Show(tab, PageStatus.Of(new FilesResult(news)));
            Assert.Equal(news.Headline, setup.ShownStatus.Headline);
            (page == "Installed Games" ? app.Main.Installed.ConnectCommand : setup.ConnectCommand).Execute(null);
            await QuietAsync(app);
            Assert.NotEqual(news.Headline, setup.ShownStatus.Headline);
            Assert.Equal((StatusKind.Ok, true), (setup.ShownStatus.Kind, tab.HasBar));
        }
    });

    // The PS2 goes off as Loadout asks for the change, before anything of it is on the disk: the next Connect says that, on each page, until its OK.
    [Fact]
    public Task AChangeThatNeverBeganIsSaidAtTheNextConnect() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplMove)
            {
                throw new IOException("The PS2 is off.");
            }
        };
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0 && !tab.JobRuns);
        await QuietAsync(app);
        Assert.Equal("The connection to the PS2 was lost", setup.ShownStatus.Headline);

        ps2.BeforeCommand = null;
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.Installed.ConnectCommand.Execute(null);
        await QuietAsync(app);
        Assert.Equal(
            ("OPL's partition wasn't changed", "The connection was lost before the PS2 changed anything. OPL works as before."),
            (app.Main.Installed.ShownStatus.Headline, app.Main.Installed.ShownStatus.Detail));
        await FilesAsync(app);
        Assert.Equal(("OPL's partition wasn't changed", true), (tab.BarTitle, tab.HasBar));
        Assert.Equal(["Try again…", "OK"], tab.BarButtons.Select(button => button.Label));
        Assert.DoesNotContain("connection to the PS2 was lost", setup.ShownStatus.Headline, StringComparison.Ordinal);
        tab.BarButtons[1].Run.Execute(null);
        await QuietAsync(app);
        setup.ConnectCommand.Execute(null);
        await QuietAsync(app);
        Assert.False(tab.HasBar);
    });

    // While the PS2 changes it, by the tab's own button too, not only by its menus.
    [Fact]
    public Task TheSizeCantBeChangedWhileItChanges() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        using var view = new PageView(setup, app.Main);
        var button = view.Button("Change size…");
        Assert.True(button.IsEnabled);
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplJobRuns && setup.ShownStatus.Kind == StatusKind.Busy);
        view.LayOut();
        Assert.Equal((false, "Wait until the job that runs is done."), (button.IsEnabled, button.ToolTip as string));

        ps2.OplStepsPerStatus = 1000;
        await QuietAsync(app);
        view.LayOut();
        Assert.True(view.Button("Change size…").IsEnabled);
    });
}
