using System.Windows.Controls;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>What an install's end says on Install: one advice about the stick, nothing to open that isn't there, and why a game has no artwork beside it.</summary>
public sealed class InstallNewsTests
{
    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);

    // "Done. You can remove X:. To play: eject it": whoever read the first sentence pulled the stick out.
    [Fact]
    public Task ADrivesResultHasOneAdviceAboutTheStick() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        await Install(app, "SLUS_200.01");
        Assert.Equal(("Installed 1 game", "To play: press Eject " + _x.Letter + ", plug the stick into the PS2, then open OPL."), (app.Main.Install.Status.Headline, app.Main.Install.Status.Detail));

        EjectIsAButton(app, app.Main.Install, _x);
    });

    // "Make OPL's partition bigger…" stood there on a USB stick's queue: what an install on the PS2 came to goes as a drive is picked, and isn't said of it.
    [Fact]
    public Task WhatAnInstallOnThePs2CameToGoesAsADriveIsPicked() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host), _x);
        await Install(app, "SLUS_200.05");
        Assert.StartsWith("Installed 1 game", app.Main.Install.Status.Headline, StringComparison.Ordinal);
        await app.Pick(_x);
        Assert.Equal((StatusKind.Idle, "1 of 1 ready to install", string.Empty), (app.Main.Install.Status.Kind, app.Main.Install.Status.Headline, app.Main.Install.Status.Link));

        // Back on the PS2 the queue says that it is there; the drive's own result stays while its Eject is still to be pressed.
        app.Main.Install.SetSelection([.. app.Main.Install.Items]);
        app.Main.Install.RemoveCommand.Execute(null);
        await Install(app, "SLUS_200.06");
        Assert.Contains("Eject " + _x.Letter, app.Main.Install.Status.Detail, StringComparison.Ordinal);
    });

    // The line of the queue goes by the target picked, once its games are read: a game on the stick already isn't "ready to install", and one that isn't goes
    // to the stick, not "to Loadout Bay".
    [Fact]
    public Task TheQueuesLineIsOfTheTargetPicked() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host), _x);
        var install = app.Main.Install;
        await app.Pick(_x);
        await Install(app, "SLUS_200.05");
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        await app.Settled();
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsWorking && ps2.InstallRequests.Count == 1);
        await app.Settled();

        await app.Pick(_x);
        await Ui.Until(() => install.Items[0].Status == Loadout.Images.QueueItemStatus.Installed);
        Assert.Equal((StatusKind.Idle, "The game in the queue is installed"), (install.Status.Kind, install.Status.Headline));

        // Another one, which the stick hasn't.
        install.SetSelection([.. install.Items]);
        install.RemoveCommand.Execute(null);
        await Ps2Tests.Queue(app, "SLUS_200.07");
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        await app.Settled();
        install.ReplaceInstalled([], null);
        Assert.Equal(("1 of 1 ready to install", "Install sends it to Loadout Bay at " + host + "."), (install.Status.Headline, install.Status.Detail));
        await app.Pick(_x);
        Assert.Equal(("1 of 1 ready to install", "Install copies it to " + _x.Letter + "."), (install.Status.Headline, install.Status.Detail));
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        await app.Settled();
        Assert.Equal("Install sends it to Loadout Bay at " + host + ".", install.Status.Detail);
    });

    // Its Eject is a button, as the one beside "Loadout Bay is on STICK" is, and the text stops short of it. A test's drive has a folder's path for its
    // letter, so the room kept is measured with a letter as Windows gives them, the widest.
    internal static void EjectIsAButton(TestApp app, object page, DriveTarget drive) => Ui.AtEachNow(() =>
    {
        using var view = new PageView(page, app.Main);
        var eject = view.Button("Eject " + drive.Letter);
        Assert.True(eject.ActualHeight >= 30);
        var usual = Ui.At(new Button { Content = "Eject W:", Style = eject.Style ?? (System.Windows.Style)eject.FindResource(typeof(Button)), Margin = eject.Margin });
        PageView.AsTheWindow(usual);
        usual.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var kept = view.All<StatusPanel>().First().EndSpace;
        Assert.True(usual.DesiredSize.Width + 8 <= kept, usual.DesiredSize.Width + " in " + kept);
    });

    // The line above says that NHDDL isn't on the drive, the result under it said to open it. Once it is got from there, the result says the way to play.
    [Fact]
    public Task WithoutNhddlOnTheDriveTheResultSaysToGetItFirst() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x, DriveLoader.Nhddl);
        await Install(app, "SLUS_200.01");
        Assert.True(app.Main.Target.Nhddl!.HasText);
        Assert.Equal("Before you eject it: Get NHDDL and Neutrino… above, unless your PS2 has them already.", app.Main.Install.Status.Detail);

        LoaderAsset Asset(string name) => new(name, new Uri("https://example.invalid/" + name), 1, "00");
        var release = new NhddlRelease(LoaderVersion.Parse("1.0.0")!, Asset("nhddl.zip"), LoaderVersion.Parse("1.6.0")!, Asset("neutrino.7z"));
        app.Nhddl = (_ => Task.FromResult(release), (_, _) => Task.FromResult(new NhddlPackage(release, [1, 2, 3], [new Loadout.Archives.SevenZipEntry("neutrino.elf", false, [4, 5, 6])])));
        app.Main.Target.Nhddl.GetCommand.Execute(null);
        await Ui.Until(() => app.Main.Target.Nhddl.HasNote);
        await app.Settled();
        Assert.Equal("To play: press Eject " + _x.Letter + ", plug the stick into the PS2, then open NHDDL.", app.Main.Install.Status.Detail);
        Assert.Equal(_x.Key, app.Main.Install.Status.Eject?.Key);
    });

    // "1 of the games has no artwork: the Logs page says why": it didn't, and the column beside the game was empty.
    [Theory]
    [InlineData(true, "No artwork found", "")]
    [InlineData(false, "No artwork: is this PC on the internet?", "No artwork: is this PC on the internet? ")]
    public Task AGameWithoutArtworkSaysWhyInItsRow(bool answers, string row, string news) => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { InstallPage = new InstallOptions() }), _x);
        app.Artwork = (_, _) => answers ? null : throw new HttpRequestException("No such host is known.");
        await app.Pick(_x);
        await Install(app, "SLUS_200.01");
        Assert.Equal(row, Assert.Single(app.Main.Install.Items).FriendlyDetail);
        Assert.Equal(StatusKind.Ok, app.Main.Install.Status.Kind);
        Assert.Equal(news + "To play: press Eject " + _x.Letter + ", plug the stick into the PS2, then open OPL.", app.Main.Install.Status.Detail);
    });

    private static async Task Install(TestApp app, string id)
    {
        await Ps2Tests.Queue(app, id);
        app.Main.Install.InstallCommand.Execute(null);
        await Ui.Until(() => !app.Main.Install.IsWorking && app.Main.Install.Status.Headline.StartsWith("Installed", StringComparison.Ordinal));
        await app.Settled();
    }
}
