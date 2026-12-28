using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Discs;

namespace Loadout.App;

/// <summary>
/// Somebody's first backup and first install, as the page stands while they run: the box where the copies will be has its text whole, and the figure
/// beside another one is the same.
/// </summary>
public sealed class FirstBackupTests
{
    // The disc's map takes the height, and the box under it, with 100 px of its own, cut off the top of "No discs backed up yet".
    [Fact]
    public Task WhileTheFirstDiscIsCopiedTheBoxUnderItHasItsTextWhole() => Ui.AtEach(
        async () =>
        {
            using var app = new TestApp();
            var page = app.Main.Backup;
            using var hold = BackupTests.Hold(app);
            await BackupTests.PutIn(app);
            using var view = new PageView(page, app.Main, 1109, 703);
            page.BackUpCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld && page.HasMap);
            Assert.False(page.HasBackups);
            (double Width, double Height)[] windows = [(1109, 703), (960, 640), (1280, 800)];
            foreach (var (width, height) in windows)
            {
                view.Resize(width, height);
                var rest = Assert.Single(view.All<RestOfPage>());
                var headline = Assert.Single(view.All<TextBlock>(), text => text.Text == "No discs backed up yet");
                var detail = Assert.Single(view.All<TextBlock>(), text => text.Text.StartsWith("Put a PS2 disc in this PC's drive", StringComparison.Ordinal));
                var box = view.Place(Box(headline));
                var said = Rect.Union(view.Place(headline), view.Place(detail));

                // What is free inside its edge: a text that reaches into that is cut there.
                var free = Box(headline).Padding;
                Assert.True(said.Top >= box.Top + free.Top && said.Bottom <= box.Bottom - free.Bottom, width + " x " + height + ": " + said + " in " + box);

                // From its top, and with the page's own bar to what the window has no room for; none where it has.
                Assert.Equal(0, rest.VerticalOffset);
                rest.ScrollToEnd();
                view.LayOut();
                Assert.True(view.Place(Box(headline)).Bottom <= view.Room.Height + 1, width + " x " + height + ": " + view.Place(Box(headline)) + " in " + view.Room);
                rest.ScrollToTop();
                view.LayOut();
                Assert.True(height < 800 || rest.ScrollableHeight == 0, rest.ScrollableHeight + " to scroll at " + width + " x " + height);
            }

            hold.LetGo();
            await BackupTests.Ended(app);

            // The list there has the height it had: it scrolls itself.
            view.Resize(960, 640);
            Assert.Equal(100, view.Named<ListView>("Backed-up discs").ActualHeight);
        },
        1,
        1.75);

    // "Installing 2 of 3 · 46%" on the rail, 45 % on the page and on the TV: one rounded, the others cut off.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheRailHasThePagesOwnFigure(bool checking) => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = app.Main.Install;
        var item = app.Game("SLUS_200.01", "Shrek 2");
        const ulong Size = 1_267_015_680;
        for (var part = 0ul; part < 1000; part++)
        {
            var done = Size * part / 1000;
            var status = checking ? new BayInstallStatus(Size, Size, Size, Checking: true) { CheckedBytes = done } : new BayInstallStatus(Size, done, done);
            Private.Call(page, "ShowProgress", new BayQueueProgress(1, 3, item, status), TimeSpan.FromSeconds(5));
            var panel = new StatusPanel { Status = page.Status };
            Assert.Equal((checking ? "Checking" : "Installing") + " 2 of 3 · " + panel.PercentText, page.Activity);
            Assert.DoesNotContain("100%", page.Activity, StringComparison.Ordinal);
        }
    });

    // The status said "100.0% of it is copied" beside "Incomplete, 99%" in the copy's row.
    [Fact]
    public Task ACopyThatMissesASectorIsNeverSaidToBeWhole() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var disc = TestApp.Disc("SLUS_200.01", 2400);
        app.Backup("SLUS_200.01", "Shrek 2", disc, half: true);
        var files = new DiscBackupFiles(app.Made("Backups"), "Shrek 2");
        var map = DiscCopyMap.Load(files.Map);
        map.Mark(0, map.Sectors - 1, DiscSectorState.ReadNormally);
        map.Save(files.Map);
        var page = app.Main.Backup;
        page.RefreshList();
        Assert.Equal("Incomplete, 99%", Assert.Single(page.Backups).ResultLabel);
        app.Discs.Put(disc);
        await BackupTests.Look(app);
        await Ui.Until(() => page.CanBackUp);
        Assert.Equal("This disc's backup is not complete", page.Status.Headline);
        Assert.Contains(" 99.9% of it is copied; ", page.Status.Detail, StringComparison.Ordinal);
    });

    private static ChamferBorder Box(DependencyObject text)
    {
        while (text is not ChamferBorder)
        {
            text = VisualTreeHelper.GetParent(text);
        }

        return (ChamferBorder)text;
    }
}
