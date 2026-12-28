using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Loadout.App.Controls;
using Loadout.Discs;

namespace Loadout.App;

/// <summary>The list of the copies in the smallest window, and what is said of one whose file is gone.</summary>
public sealed class BackupListTests
{
    // One long name gave the list a bar of its own, with "Not checked yet" and whether it is on the PS2 past the edge: the name gives way now.
    [Fact]
    public Task ALongNamePushesNothingOutOfTheSmallestWindow() => Ui.AtEach(
        async () =>
        {
            using var app = new TestApp();
            app.Backup("SLUS_200.01", "Need for Speed - Most Wanted [SLUS-21267]");
            app.Backup("SLUS_200.02", "Baldur's Gate - Dark Alliance II (Europe) (En,Fr,De,Es,It) (v2.00) [SLES-53039]");
            var page = app.Main.Backup;
            page.RefreshList();
            using var view = new PageView(page, app.Main, 1280, 800);
            (double Width, double Height)[] windows = [(960, 640), (1280, 800), (1920, 1080), (960, 640)];
            foreach (var (width, height) in windows)
            {
                view.Resize(width, height);
                await Ui.Idle();
                view.LayOut();
                var list = view.Named<ListView>("Backed-up discs");
                var rows = PageView.Under<ScrollViewer>(list).First();
                Assert.True(rows.ExtentWidth <= rows.ViewportWidth + 0.5, $"{width} x {height}: {rows.ExtentWidth} in {rows.ViewportWidth}");
                var chips = PageView.Under<TextBlock>(list).Where(text => text.Text == "NOT CHECKED YET").ToList();
                Assert.All(chips, chip => Assert.True(chip.TranslatePoint(new Point(chip.ActualWidth, 0), list).X < list.ActualWidth));
            }
        },
        1,
        1.75);

    // "… so it is kept as an ISO.", of an ISO that isn't there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ACopyWhoseFileIsGoneIsntSaidToBeKept(bool toChd) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "Gone");
        var page = app.Main.Backup;
        page.RefreshList();
        var files = new DiscBackupFiles(app.Made("Backups"), "Gone");
        if (!toChd)
        {
            page.SetPicked([.. page.Backups]);
            page.ConvertToChdCommand.Execute(null);
            await Ui.Until(() => page.Writes.Count == 0 && File.Exists(files.Chd) && !File.Exists(files.Image));
        }

        page.SetPicked([.. page.Backups]);
        File.Delete(toChd ? files.Image : files.Chd);
        (toChd ? page.ConvertToChdCommand : page.ConvertToImageCommand).Execute(null);
        await Ui.Until(() => page.Writes.Count == 0 && page.Status.Kind == StatusKind.Warn);
        Assert.Equal(toChd ? "Gone wasn't compressed" : "Gone wasn't converted", page.Status.Headline);
        Assert.Equal("Its file is not in the backup folder any more, so there is nothing to " + (toChd ? "compress." : "convert."), page.Status.Detail);
    });
}
