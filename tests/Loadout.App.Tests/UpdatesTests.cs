using Loadout.Drives;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>Update now over the app's one list of what runs: nothing is downloaded, replaced or restarted while something runs, and it is named.</summary>
public sealed class UpdatesTests
{
    [Fact]
    public Task UpdateNowWaitsForAnInstallAndNamesIt() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        await app.Pick(x);
        var folder = app.Made("App");
        File.WriteAllText(Path.Combine(folder, "LoadoutPS2.exe"), "old");
        var installer = new UpdateInstaller(new HttpClient(app.Net), "0.0.0", folder, Path.Combine(folder, "data", "update"), new NoCheck());
        using var update = new UpdateViewModel(Offer(), app.Main.Settings, installer, null, app.Main.UpdateWaits, app.Log);
        using var game = await DrivesTests.Running(app, x);

        Assert.False(await update.UpdateAsync());

        Assert.Equal("Loadout is installing on STICK (" + x.Letter + "). Update when that is done.", update.Status);
        Assert.Contains("An install on STICK", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
        Assert.Empty(app.Net.Asked);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling);

        // Then it begins; there is no network here, which it says.
        Assert.False(await update.UpdateAsync());
        Assert.Contains("broke off", update.Status, StringComparison.Ordinal);
        Assert.Equal(["https://example.invalid/Loadout.zip"], app.Net.Asked);
        app.Net.Asked.Clear();
    });

    [Fact]
    public Task TheSavesBackupsMoveHoldsBothTheirFolders() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        var y = TestApp.Drive("CARD", 0x2222);
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { SavesFolder = Path.Combine(x.Root, "Saves") }), x, y);

        await app.Settled();

        // Its way there is Windows' folder dialog.
        typeof(SettingsViewModel).GetProperty(nameof(SettingsViewModel.MovingSavesTo))!.SetValue(app.Main.Settings, Path.Combine(y.Root, "Saves"));
        Private.Call(app.Main.Settings, "SetMovingSaves", true);

        Assert.False(app.Main.Target.Eject!.CanEjectDrive(x));
        Assert.False(app.Main.Target.Eject.CanEjectDrive(y));
        Assert.Contains("moving the saves backups", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
        Assert.Contains("moving the saves backups", app.Main.UpdateWaits(), StringComparison.Ordinal);
        Private.Call(app.Main.Settings, "SetMovingSaves", false);
        Assert.True(app.Main.Target.Eject.CanEjectDrive(x));
        Assert.Null(app.Main.UpdateWaits());
    });

    private static UpdateOffer Offer()
    {
        var download = new ReleaseAsset("Loadout.zip", new Uri("https://example.invalid/Loadout.zip"), 1000);
        var release = new PublishedRelease(AppVersion.Parse("99.0.0"), new Uri("https://example.invalid/v99"), "notes", [download]);
        return new UpdateOffer(release, download, [release]);
    }

    private sealed class NoCheck : IExecutableCheck
    {
        public string? Problem(string executable, AppVersion version) => "Never here.";
    }
}
