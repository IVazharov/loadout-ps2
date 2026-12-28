using System.Net;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Interop;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The PS2's address in Settings: it stays while a job works on the PS2 there, what a page still shows of another address says so, and what was said of an
/// address tried goes with it.
/// </summary>
public sealed class Ps2AddressTests
{
    // --- While a job works ---

    // INSTALL TO, GAMES ON, the rail and Settings name the PS2 of the job by the address: one typed, or found, meanwhile would stand in its place.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhileAnInstallWaitsTheAddressStays(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        await two.OpenEveryPage();
        var (main, settings) = (two.Main, two.Main.Settings);
        using var page = new PageView(settings, main);
        var box = Assert.Single(page.All<AddressEditor>());
        var find = page.Named<Button>(BaySearch.Button);
        Assert.Equal((true, true, true), (settings.CanEditAddress, box.IsEnabled, find.IsEnabled));
        var help = settings.AddressNote;

        using var first = await DrivesTests.Running(two.App, Stick(two));
        var waits = Install(two);
        await Ui.Idle();
        page.LayOut();
        var why = several ? "Once the install on Living room is done" : "Once the install on the PS2 is done";
        Assert.Equal((false, false, why, true), (settings.CanEditAddress, settings.CanFind, settings.AddressNote, settings.NoteIsPlain));
        Assert.Equal((false, false, why, why), (box.IsEnabled, find.IsEnabled, find.ToolTip, find.ToolTip));
        Assert.True(ToolTipService.GetShowOnDisabled(find));
        Assert.Contains(why, page.Texts);
        foreach (var (can, tip) in new[] { (main.Installed.CanFind, main.Installed.FindTip), (main.Apps.CanFind, main.Apps.FindTip), (main.Setup.CanFind, main.Setup.FindTip) })
        {
            Assert.Equal((false, why), (can, tip));
        }

        // What was typed just before, or found, comes too late.
        var before = Names(two);
        settings.Host = two.BedroomAt;
        settings.Use(new FoundBay(IPAddress.Parse(two.BedroomAt), ProductInfo.Version, 0, true));
        await Ui.Idle();
        Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (settings.Host, settings.Ps2Key));
        Assert.Equal(before, Names(two));
        Assert.Contains(two.App.Log.Recent, line => line == "The PS2's address stays " + two.LivingAt + ". " + why + ", it can be changed.");

        first.LetGo();
        await waits;
        await two.Quiet();
        page.LayOut();
        Assert.Equal((true, true, help, true, true), (settings.CanEditAddress, settings.CanFind, settings.AddressNote, box.IsEnabled, find.IsEnabled));
        Assert.True(main.Installed.CanFind && main.Apps.CanFind && main.Setup.CanFind);
        settings.Host = two.BedroomAt;
        Assert.Equal((two.BedroomAt, null), (settings.Host, settings.Ps2Key));
    });

    // The box takes what was typed after a pause: a job that begins in that pause keeps the address, and the box shows it again.
    [Fact]
    public Task WhatWasTypedAsAJobBeganIsTakenOutOfTheBox() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        using var page = new PageView(two.Main.Settings, two.Main);
        var parts = PageView.Under<TextBox>(Assert.Single(page.All<AddressEditor>())).ToList();
        using var first = await DrivesTests.Running(two.App, Stick(two));
        parts[3].Text = "99";
        var waits = Install(two);
        await Ui.Until(() => string.Join('.', parts.Select(part => part.Text)) == two.LivingAt);
        Assert.Equal(two.LivingAt, two.Main.Settings.Host);
        first.LetGo();
        await waits;
        await two.Quiet();
    });

    // Nor does a search go on whose find it couldn't take.
    [Fact]
    public Task ASearchEndsAsAJobBegins() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        using var network = TwoPs2s.NetworkWithoutAnEnd();
        using var first = await DrivesTests.Running(two.App, Stick(two));
        var settings = two.Main.Settings;
        settings.FindBayCommand.Execute(null);
        await Ui.Until(() => settings.IsFinding);
        var waits = Install(two);
        await Ui.Until(() => !settings.IsFinding);
        Assert.Equal((false, "Once the install on Living room is done"), (settings.CanFind, settings.AddressNote));
        first.LetGo();
        await waits;
        await two.Quiet();
        Assert.True(settings.CanFind);
    });

    // The install ends while a window of Windows' own is open, such as the one Add files… opens, and that is then cancelled: nothing keeps the address any more.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhatEndsBehindAWindowGivesTheAddressBack(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        await two.OpenEveryPage();
        using var first = await DrivesTests.Running(two.App, Stick(two));
        var waits = Install(two);
        await Ui.Idle();
        Assert.False(two.Main.Settings.CanEditAddress);
        ComponentDispatcher.PushModal();
        try
        {
            first.LetGo();
            await waits;
            await two.Quiet();
            Assert.False(two.Main.Settings.CanEditAddress);
        }
        finally
        {
            ComponentDispatcher.PopModal();
        }

        await two.Quiet();
        NothingHoldsIt(two);
    });

    // A change to a memory card was cut short, and the question that the Connect asks about it is answered yes, where nothing is backed up after it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhatAConnectPutsRightGivesTheAddressBack(bool several) => Ui.Run(async () =>
    {
        const string There = "BASLUS-20675SAVE";
        var when = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
        var save = SaveBackupsTests.Kh2Save();
        using var two = new TwoPs2s(
            app =>
            {
                app.SaveStore.SetAnswer(TwoPs2s.LivingKey, false);
                new CardJobs(app.SaveStore, app.Folder).Open(
                    new CardJobRecord(
                        0, CardJobKind.WriteRealCard, CardSource.OfSlot(TwoPs2s.LivingKey, 0), string.Empty, save.Folder, "KINGDOM HEARTS II", false, null, save.ContentHash, null,
                        [.. save.Files.OrderBy(file => file.Name == "icon.sys").Select(file => (file.Name, (long)file.Data.Length))], [There, save.Folder], DateTimeOffset.UtcNow)
                    {
                        CardTimes = [(There, when)],
                        FileHashes = [.. save.Files.Select(file => (file.Name, Convert.ToHexStringLower(SHA256.HashData(file.Data))))],
                    },
                    null,
                    null);
            },
            met: several);
        two.Living.Cards[0] = new FakeCard().WithFolder(There, when).WithFolder(save.Folder).WithFile(save.Folder + "/data.bin", save.Files.Single(file => file.Name == "data.bin").Data);
        var asked = 0;
        two.App.Confirm = _ => ++asked > 0;
        two.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => asked > 0);
        await two.Quiet();
        NothingHoldsIt(two);
    });

    // Settings shows what holds now, whatever ended without a word.
    [Fact]
    public Task SettingsLooksAnewWheneverItIsShown() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        await two.Quiet();
        var settings = two.Main.Settings;
        var rule = settings.WhyAddressStays;
        settings.WhyAddressStays = () => "Once the install on the PS2 is done";
        settings.AddressMayStay();
        settings.WhyAddressStays = rule;
        Assert.False(settings.CanEditAddress);
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == two.Main.Logs);
        await two.Quiet();
        Assert.False(settings.CanEditAddress);
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == settings);
        await two.Quiet();
        NothingHoldsIt(two);
    });

    private static void NothingHoldsIt(TwoPs2s two)
    {
        var main = two.Main;
        Assert.Equal((null, null, true, true), (main.WhyNoOtherPs2(), main.Ps2s.Why, main.Settings.CanEditAddress, main.Settings.CanFind));
        Assert.True(main.Installed.CanFind && main.Apps.CanFind && main.Setup.CanFind);
        Assert.DoesNotContain("Once ", main.Settings.AddressNote, StringComparison.Ordinal);
    }

    // --- Another address than the list's ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AListReadAtAnotherAddressSaysWhoseItIs(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        var (games, settings) = (two.Main.Installed, two.Main.Settings);

        // No list, no line.
        settings.Host = two.BedroomAt;
        Assert.Equal((null, false), (games.ListNote, games.HasListNote));
        settings.Host = two.LivingAt;
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        Assert.Null(games.ListNote);

        settings.Host = two.BedroomAt;
        var says = "This is the list of " + (several ? "Living room" : "the PS2 at " + two.LivingAt) + ". Connect reads the PS2 at " + two.BedroomAt + ".";
        Assert.Equal((says, true), (games.ListNote, games.HasListNote));
        using (var page = new PageView(games, two.Main))
        {
            Assert.Contains(says, page.Texts);
        }

        settings.Host = two.LivingAt;
        Assert.Null(games.ListNote);

        // The PS2 picked that got another address is the list's own.
        two.Main.Ps2s.GoTo("127.0.9.9", TwoPs2s.LivingKey);
        Assert.Null(games.ListNote);
    });

    // A Connect there: the line goes with the list.
    [Fact]
    public Task TheLineGoesOnceTheOtherIsRead() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        two.Main.Settings.Host = two.BedroomAt;
        Assert.NotNull(two.Main.Installed.ListNote);
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal(("Connected to Bedroom", null), (two.Main.Installed.Status.Headline, two.Main.Installed.ListNote));
    });

    // Typed, never connected, and Loadout started again: the PS2 that was there last is the one picked, in Settings' list as in GAMES ON.
    [Fact]
    public Task AfterARestartTheRowOfTheAddressIsChosen() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Key = null }));
        await Ui.Idle();
        Assert.Equal((TwoPs2s.LivingKey, "Living room"), (two.Main.Ps2s.PickedKey, two.Main.Target.Selected.Label));
        Assert.Equal([true, false], two.Main.Ps2s.Rows.Select(row => row.IsPicked));
        Assert.True(two.Main.Ps2s.SelectedRow!.IsPicked);
    });

    // --- What was said of an address that isn't set any more ---

    // The settings of a game weren't read, as another PS2 answers at the address typed. Not now, or the address typed back, and they are the list's again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhatWasSaidUnderAGameGoesWithTheAddress(bool byNotNow) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        var (games, settings) = (two.Main.Installed, two.Main.Settings);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        settings.Host = two.BedroomAt;
        games.SelectedGame = games.Games[1];
        games.SetSelection([games.Games[1]]);
        await Ui.Until(() => games.DetailsHelpIsError);
        Assert.Contains("Another PS2 answers at " + two.BedroomAt + " now", games.DetailsHelp, StringComparison.Ordinal);

        if (byNotNow)
        {
            two.App.Questions.Clear();
            games.ConnectCommand.Execute(null);
            await two.Quiet();
            Assert.Equal(Ps2Texts.AddTitle, Assert.Single(two.App.Questions).Title);
        }
        else
        {
            settings.Host = two.LivingAt;
        }

        await Ui.Until(() => !games.IsReadingSettings && !games.DetailsHelpIsError);
        Assert.Equal((two.LivingAt, true), (settings.Host, games.CanEditSettings));
        Assert.DoesNotContain("answers at", games.DetailsHelp, StringComparison.Ordinal);
    });

    // The same in the status of every page.
    [Fact]
    public Task WhatThePagesSaidGoesWithTheAddressToo() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.App.Confirm = _ => true;
        await two.OpenEveryPage();
        var main = two.Main;
        await Ps2Tests.Queue(two.App, "SLUS_200.05");
        main.Settings.Host = two.BedroomAt;
        main.Installed.SetSelection([main.Installed.Games[0]]);
        main.Installed.RemoveCommand.Execute(null);
        await two.Quiet();
        main.Apps.SelectedApp = main.Apps.Apps.Single(row => row.View.App?.Title == "Living app");
        main.Apps.RemoveCommand.Execute(null);
        await two.Quiet();
        main.Setup.ShowsOplTab = true;
        main.Setup.Show(main.Setup.OplTab!, PageStatus.Warn(Ps2Texts.AnswersAt(two.BedroomAt, TwoPs2s.BedroomKey, TwoPs2s.LivingKey), "Nothing was changed."), log: false);
        var headline = "Bedroom answers at " + two.BedroomAt + " now, not Living room";
        Assert.Equal((headline, headline, headline), (main.Installed.Status.Headline, main.Apps.Status.Headline, main.Setup.Status.Headline));
        Assert.Equal("The list is Living room's, so nothing on Bedroom was changed. Connect again to see what's on it.", main.Installed.Status.Detail);

        main.Settings.Host = two.LivingAt;
        await two.Quiet();
        Assert.Equal("Connected to Living room", main.Installed.Status.Headline);
        Assert.DoesNotContain(new[] { main.Installed.Status, main.Apps.Status, main.Setup.Status, main.Install.Status }, status => status.LogLine.Contains("answers at", StringComparison.Ordinal));
        Assert.Equal((StatusKind.Ok, "Living"), (main.Apps.Status.Kind == StatusKind.Warn ? StatusKind.Warn : StatusKind.Ok, main.Apps.Apps.Any(row => row.View.App?.Title == "Living app") ? "Living" : string.Empty));
    });

    private static Loadout.Drives.DriveTarget Stick(TwoPs2s two)
    {
        var stick = TestApp.Drive("STICK", 0x1111);
        two.App.Drives.Now(stick);
        return stick;
    }

    // An install to the PS2, which waits for the one to the stick.
    private static Task<(BayQueueResult? Result, string? NotStarted)> Install(TwoPs2s two) => two.Main.Install.InstallNowAsync(
        two.Main.Install.Target, two.App.Game("SLUS_200.06", "Second"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);

    // What names the PS2 a job works on: the target picker, the rail, Settings' rows and the backup's line.
    private static string Names(TwoPs2s two) => string.Join(
        " | ",
        [two.Main.Target.Selected.Label, two.Main.Ps2s.RailLabel, .. two.Main.Ps2s.Rows.Select(row => row.Name + " " + row.IsPicked + " " + row.Detail), two.Main.Settings.AutoBackupNote]);
}
