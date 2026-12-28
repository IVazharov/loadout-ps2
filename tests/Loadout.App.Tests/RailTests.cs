using System.IO;
using Loadout.Cards;
using Loadout.Files;

namespace Loadout.App;

/// <summary>The menu on the left: what each page is called there and what its tooltip adds, for somebody who looks for their saves.</summary>
public sealed class RailTests
{
    // The rail is 200 pixels wide at every window size; an item keeps 24 before its name and 8 after it (MainWindow.xaml, Controls.xaml).
    private const double Room = 200 - 24 - 8;

    [Fact]
    public Task EachPageIsNamedAsItsHeadingSays() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.Equal(["Installed Games", "Install", "Back up discs", "Artwork", "Apps", "PS2 Setup", "Settings", "Logs", "About"], app.Main.Pages.Select(page => page.Title));
        Assert.Equal(Enumerable.Range(1, 9), app.Main.Pages.Select(page => page.Number));

        // Saves, memory cards and files are named where they are, and where somebody looks for them first.
        Assert.Equal("PS2 Setup (Ctrl+6)\nOPL's settings, the PS2's start-up menu, your saves and memory cards, and the PS2's files.", app.Main.Pages[5].ToolTip);
        Assert.Equal("Back up discs (Ctrl+3)\nCopies PS2 discs to this PC. Saves, memory cards and the PS2's files are on PS2 Setup.", app.Main.Pages[2].ToolTip);
        Assert.Equal("Install (Ctrl+2)", app.Main.Pages[1].ToolTip);
    });

    // A job's line under the pages, a link: with 24 at its left and 16 at its right, at its own size. The rest of a line too long is cut in the middle of a number.
    [Fact]
    public Task EachLineOfAFilesJobFitsTheRail() => Ui.AtEach(() =>
    {
        const double Line = 200 - 24 - 16;
        string[] lines =
        [
            FilesTexts.CopyingRail(0, 1), FilesTexts.CopyingRail(999, 1000), FilesTexts.CopyingRail(1044, 2000), FilesTexts.CopyingRail(887, 888),
            FilesTexts.CopyingRail(8887, 8888), FilesTexts.DeletingRail, FilesTexts.ReadingCardsRail, FilesTexts.ReadingFilesRail,
            FilesTexts.RemovingOldRail(3, 3, beside: true),
        ];
        Assert.All(lines, line => Assert.InRange(StatusFitTests.WidthOf(FilesTexts.Rail(FilesJobKind.Delete, line, 100), 13), 20, Line));
        Assert.InRange(StatusFitTests.WidthOf(FilesTexts.Rail(FilesJobKind.CopyToPs2, FilesTexts.CopyingRail(88_887, 88_888), 88), 13), 20, Line);

        // An install's, from the Install page; and those without a percentage.
        Assert.InRange(StatusFitTests.WidthOf("Installing 100 of 145 · 100%"), 20, Line);
        Assert.All(
            Enum.GetValues<FilesJobKind>().SelectMany(kind => new[] { FilesTexts.Rail(kind, null, null), FilesTexts.Rail(kind, null, null, begun: false) })
                .Append(FilesTexts.LookingAtList.RailLine!).Append(FilesTexts.RemovingOldRail(1, 1)).Append(FilesTexts.RemovingOldRail(3, 3)),
            line => Assert.InRange(StatusFitTests.WidthOf(line, 13), 20, Line));
        Assert.True(StatusFitTests.WidthOf("Copying files · 1,045 of 2,000", 13) > Line);

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        // The figures above are the window's.
        Assert.Contains("<StackPanel DockPanel.Dock=\"Bottom\" Margin=\"24,0,16,24\">", File.ReadAllText(Path.Combine(root.FullName, "src", "Loadout.App", "Views", "MainWindow.xaml")), StringComparison.Ordinal);
    });

    // A job on a memory card has the same line: its count is whole with a hundred saves and more, as a full card can hold.
    [Fact]
    public Task EachLineOfACardJobFitsTheRail() => Ui.AtEach(() =>
    {
        string?[] lines =
        [
            .. new[]
            {
                CardTexts.BackUpBusy(145, "memory card 1", "PS2 Saves", 100), CardTexts.ExportBusy(145, "memory card 1", "Saves", 100), CardTexts.WholeCardBusy("memory card 1", 100, 145, "PS2 Saves"),
                CardTexts.WholeCardBusy("memory card 1", 0, 0, "PS2 Saves"), CardTexts.CopyBusy("memory card 2", default, "ICO", 100, 145, moving: false), CardTexts.CopyBusy("memory card 2", default, "ICO", 100, 145, moving: true),
                CardTexts.AddBusy("memory card 2", default, "ICO", 100, 145), CardTexts.DeleteBusy("memory card 1", default, 100, 145, 145), CardTexts.PutBackBusy("memory card 1", default, 100, 145),
                CardTexts.RestoreBusy("ICO", "memory card 1", default), CardTexts.PuttingBack("memory card 1"), CardTexts.Formatting("memory card 1", default),
            }.Select(news => news.RailLine),
        ];
        Assert.Equal("Backing up 100 of 145", lines[0]);
        Assert.All(lines, line => Assert.InRange(StatusFitTests.WidthOf(line!, 13), 20, 200 - 24 - 16));
        Assert.True(StatusFitTests.WidthOf("Backing up saves · 100 of 145", 13) > 200 - 24 - 16);
    });

    // A name is never cut there, also where Windows shows text at 150%. Loadout's own text doesn't follow that setting; it would still fit.
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public Task EachNameFitsTheRail(double scale) => Ui.AtEach(() =>
    {
        using var app = new TestApp();
        Assert.All(app.Main.Pages, page => Assert.InRange(StatusFitTests.WidthOf(page.Title, 14 * scale), 20, Room));
        Assert.True(StatusFitTests.WidthOf("Back up discs, saves and memory cards", 14 * scale) > Room);

        // The figures above are the window's.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var view = Path.Combine(root.FullName, "src", "Loadout.App");
        Assert.Contains("<ColumnDefinition Width=\"200\" />", File.ReadAllText(Path.Combine(view, "Views", "MainWindow.xaml")), StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Padding\" Value=\"24,0,8,0\" />", File.ReadAllText(Path.Combine(view, "Themes", "Controls.xaml")), StringComparison.Ordinal);
    });
}
