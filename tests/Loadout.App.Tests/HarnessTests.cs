using System.Windows;
using System.Windows.Controls;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>That these tests see what they are for, and touch nothing of the user's.</summary>
public sealed class HarnessTests
{
    [Fact]
    public Task ACommandsChangeFromAnotherThreadFailsLoudly() => Ui.Run(async () =>
    {
        // The canary: what a WPF button does to whoever tells it from another thread. A change like that anywhere in the App ends in this
        // error, in the disc copier's thread for one, so a test over a watched app can't miss it.
        var command = new RelayCommand(() => { });
        var button = new Button { Command = command };

        // By its type alone, as WPF says it in Windows' language; from the window's own thread nothing is thrown.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(command.RaiseCanExecuteChanged));
        command.RaiseCanExecuteChanged();
        Assert.Same(command, button.Command);
    });

    [Fact]
    public Task APropertyToldFromAnotherThreadIsWrittenDown() => Ui.Run(async () =>
    {
        var ticks = new InstallTicks(new InstallOptions(), _ => { });
        var watch = new Watch().On(ticks);

        ticks.SendArtwork = false;
        Assert.Empty(watch.Elsewhere);
        await Task.Run(() => ticks.SendArtwork = true);

        Assert.Equal(["InstallTicks.SendArtwork"], watch.Elsewhere);
    });

    [Fact]
    public Task WhatAViewModelThrowsIntoTheWindowIsSeen() => Ui.Run(async () =>
    {
        _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException("Here.")));
        await Ui.Idle();

        Assert.Equal("Here.", Assert.Single(Ui.TakeThrown()).Message);
    });

    [Fact]
    public async Task AWindowsThreadHeldForEverFailsItsTestInPlaceOfHangingTheRun()
    {
        using var never = new ManualResetEventSlim();
        var held = Ui.Post(() => never.Wait(TimeSpan.FromSeconds(30)));

        Assert.False(await Ui.Ends(held, TimeSpan.FromMilliseconds(300)));
        never.Set();
        Assert.True(await Ui.Ends(held, TimeSpan.FromSeconds(20)));
    }

    // And in the app's own type, which its styles name by where it is in the program; WPF draws in Segoe UI, some percent wider, where it isn't found.
    [Fact]
    public Task APageIsDrawnInTheAppsOwnType() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var view = new PageView(app.Main.Settings, app.Main);
        Assert.All(view.All<TextBlock>().Where(text => text.Text.Length > 0 && text.FontFamily.Source.Contains("Barlow", StringComparison.Ordinal)), text =>
        {
            Assert.True(new System.Windows.Media.Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch).TryGetGlyphTypeface(out var face), text.Text);
            Assert.All(face.FamilyNames.Values, name => Assert.StartsWith("Barlow", name, StringComparison.Ordinal));
        });
        Assert.Contains(view.All<TextBlock>(), text => text.FontFamily.Source.Contains("Barlow", StringComparison.Ordinal));
    });

    // A page is laid out as on a display at 100 %, whatever this PC's is at, and each text on it at the scaling a test asks for.
    // A page asks the application for its colours: a theme that the test before chose on Settings would stand there beside the page's own.
    [Fact]
    public async Task AThemeOneTestChoseIsGoneForTheNext()
    {
        await Ui.Run(() =>
        {
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary());
            return Task.CompletedTask;
        });
        await Ui.Run(() =>
        {
            Assert.Empty(Application.Current.Resources.MergedDictionaries);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task APageIsLaidOutAtTheTestsScalingNotThePcs()
    {
        await Ui.Run(() => Assert.Equal((1, 1), Of(new TextBlock())));
        var seen = new List<double>();
        await Ui.AtEach(() =>
        {
            using var app = new TestApp();
            using var view = new PageView(app.Main.Settings, app.Main);
            Assert.All(view.All<TextBlock>(), text => Assert.Equal((Ui.Scaling, Ui.Scaling), Of(text)));
            seen.Add(Of(view.All<TextBlock>().First()).X);
        });
        Assert.Equal([1, 1.25, 1.5, 1.75], seen);

        static (double X, double Y) Of(System.Windows.Media.Visual visual) => System.Windows.Media.VisualTreeHelper.GetDpi(visual) is var dpi ? (dpi.DpiScaleX, dpi.DpiScaleY) : default;
    }

    [Fact]
    public Task WhatACommandMeetsThatNoPageHandlesFailsItsTest() => Ui.Run(() =>
    {
        var app = new TestApp();
        app.Unexpected.Add(new InvalidOperationException("Nobody's."));

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(app.Dispose);

        // And nothing of the test stays on the PC.
        Assert.False(Directory.Exists(app.Folder));
    });

    [Fact]
    public Task ALineOnLogsFromAnotherThreadNeverWaitsForTheWindow() => Ui.Run(async () =>
    {
        // At closing the window waits for a disc copy; a copy that waited for the window to show its line would wait for ever.
        var log = new Loadout.Core.OperationLog();
        var logs = new LogsViewModel(log);

        Assert.True(Task.Run(() => log.Add("From the copier.")).Wait(TimeSpan.FromSeconds(10)));

        await Ui.Idle();
        Assert.Equal("From the copier.", Assert.Single(logs.Lines).Text);
    });

    [Fact]
    public Task TheAppsCommandsHaveTheirButtons() => Ui.Run(() =>
    {
        using var app = new TestApp();

        // Every page's commands: fewer means that a page is no longer reached.
        Assert.InRange(app.Watch.Commands, 80, 1000);
    });

    [Fact]
    public Task EveryFolderOfTheAppIsTheTestsOwn() => Ui.Run(async () =>
    {
        var data = Path.Combine(AppContext.BaseDirectory, PortableData.DataFolderName);
        var before = Directory.Exists(data);
        using (var app = new TestApp())
        {
            foreach (var page in app.Main.Pages)
            {
                app.Main.SelectedPage = page;
                await Ui.Idle();
            }

            Assert.All(
                [
                    UserFolders.Documents, AppSettings.DefaultSavesFolder, AppSettings.DefaultFilesFolder, Loadout.Setup.SetupCopies.RootIn(AppSettings.DefaultFilesFolder),
                    app.Main.Settings.SavesFolder, app.Main.Settings.BackupFolder, app.Main.Setup.CopiesRoot(), app.Database, ErrorLog.PathOnDisk, Path.GetTempPath(),
                ],
                path => Assert.StartsWith(Ui.Folder, path, StringComparison.OrdinalIgnoreCase));
            Assert.Empty(app.Net.Asked);
        }

        // Loadout's own data folder lies beside the program: these tests have none. And no search of the network, ever.
        Assert.Equal(before, Directory.Exists(data));
        Assert.True(StartOptions.Current.Search.Off);
    });

    [Fact]
    public void TheUsersFoldersAreAskedForInOnePlace()
    {
        // What the test before this one can't see: a call that goes round UserFolders would reach the user's own Documents.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var found = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("SpecialFolder", StringComparison.Ordinal))
            .Select(Path.GetFileName);

        Assert.Equal(["UserFolders.cs"], found);
    }
}
