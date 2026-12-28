using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Loadout.App.Controls;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Files;
using Loadout.Images;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// The lines a first-time user needs whole, laid out in the app's own type at the smallest window, 960 px wide: a status panel has two lines for
/// them and cuts the rest, where the next step stands. Nothing is shown for it: a TextBlock of no window is measured, at each scaling a display has.
/// </summary>
public sealed class StatusFitTests
{
    // Most displays are at 100 %, where the letters are wide, and two of these texts were cut there while they fitted at 175 %.
    private static readonly double[] Scalings = [.. Ui.Scalings, 2, 2.25, 2.5, 3];

    // The longest an address gets, and a drive's label: FAT32 and exFAT take 11 characters.
    private const string Host = "192.168.176.200";
    private const string Label = "MY PASSPORT";

    // And one without a label, which goes by its model.
    private const string Model = "Kingston DataTraveler 3.0";

    // The panel's room at 960 px: the window's own edges, the rail and the page's margins off, then the icon's side; a link or Eject, laid over
    // its end, takes more than the margin it has otherwise (StatusPanel.ApplyEndSpace, MainWindow.xaml).
    private const double Panel = 960 - 16 - 200 - 48;
    private const double Plain = Panel - 52 - 20;
    private const double BesideEjectButton = Panel - 52 - 124;
    private const double BesideDetails = Panel - 52 - 100;

    private static double BesideSettings => Beside(SetupTexts.SettingsLink);

    private static double Beside(string link) => Panel - 52 - (WidthOf(link) * 1.1) - 30 - 40;

    [Fact]
    public Task AFailedConnectSaysAllOfItBesideItsLink() => Ui.AtEach(() =>
    {
        const string Part = "Searched 192.168.176.0/24 of a larger network.";
        Fits(BesideSettings, BayFinder.NoneFound(new BaySearchResult([], false, Part)).Detail);
        Fits(BesideSettings, BaySearch.NoAnswerNorFound(Host, new BaySearchResult([], false, Part)));
        Fits(BesideSettings, SetupTexts.CantReach(Host, new DateTimeOffset(2026, 12, 25, 20, 48, 0, TimeSpan.Zero)).Detail);
        Fits(BesideSettings, BaySearch.NoAnswerCheckAddress(Host) + " The list is from before.");
        Fits(BesideSettings, BaySearch.NoAddress(new NetworkSearch(off: false, () => [], (_, _, _) => Task.FromResult<IReadOnlyList<FoundBay>>([]))));
    }, Scalings);

    [Fact]
    public Task WhatToDoWithoutAHardDiskFits() => Ui.AtEach(() => Fits(Plain, BayWire.NoHardDiskForGames), Scalings);

    [Fact]
    public Task HowToPlayIsNeverWhatIsCut() => Ui.AtEach(() =>
    {
        var labelled = TestApp.Drive(Label, 0x1111) with { Root = "E:\\" };
        foreach (var (drive, device) in new[] { labelled, labelled with { Label = string.Empty, Model = Model } }.SelectMany(drive => Enum.GetValues<DriveDevice>().Select(device => (drive, device))))
        {
            var target = InstallTarget.On(drive, DriveSetup.For(drive, device, DriveLoader.Both));
            foreach (var said in new[] { Said(target, 1, 1), Said(target, 45, 12), Said(target, 45, 1) })
            {
                Fits(BesideEjectButton, target.Finished(said.Detail, said.Play));
            }

            // One's own picture that couldn't go over the drive's, which is all this game had to get.
            var stays = "Its artwork wasn't copied: " + OwnPictureTexts.NotKeptFirst("the drive", "There's no room on C:.");
            var one = InstallQueueSummary.Installed([new BayQueueResult(Game(), BayInstallOutcome.Installed, "x") { ArtworkMissing = true, ArtworkWhy = stays }], target);
            Fits(BesideEjectButton, target.Finished(one.Detail, one.Play));

            var without = target with { LacksNhddl = true };
            Fits(BesideEjectButton, without.Finished(Said(without, 45, 12).Detail, Said(without, 45, 12).Play));
        }

        var ps2 = InstallTarget.Ps2(Host);
        foreach (var said in new[] { Said(ps2, 1, 1), Said(ps2, 45, 12) })
        {
            Fits(Plain, ps2.Finished(said.Detail, said.Play));
        }
    }, Scalings);

    // An install from Back up discs that failed, beside the link to the copy's report: why, that the copy is there, and what to press.
    [Fact]
    public Task WhatToDoAfterAFailedInstallIsNeverWhatIsCut() => Ui.AtEach(() =>
    {
        var ps2 = InstallTarget.Ps2(Host);
        var drive = TestApp.Drive(Label, 0x1111) with { Root = "E:\\" };
        foreach (var copy in Enum.GetValues<Loadout.Discs.CopyOnPc>())
        {
            Fits(BesideDetails, Loadout.Discs.BackupTexts.NotInstalled("The connection to Loadout Bay was lost.", BayInstallOutcome.Failed, ps2, copy));
            Fits(BesideDetails, Loadout.Discs.BackupTexts.NotInstalled("It needs 7.90 GB and the PS2 has 3.10 GB free.", BayInstallOutcome.DoesNotFit, ps2, copy));
            Fits(BesideDetails, Loadout.Discs.BackupTexts.NotInstalled(Label + " (E:) is no longer there.", BayInstallOutcome.NotRun, InstallTarget.On(drive, null), copy));
        }
    }, Scalings);

    // What waits as it isn't known which partition OPL uses, or while the PS2 changes it: beside the way there, where there is one.
    [Fact]
    public Task WhatWaitsForOplsPartitionFits() => Ui.AtEach(() =>
    {
        double Beside(string link) => link.Length == 0 ? Plain : Panel - 52 - (WidthOf(link) * 1.1) - 30 - 40;
        var ps2 = InstallTarget.Ps2(Host);
        foreach (var why in new[] { FilesTexts.OplChooseFirst, FilesTexts.OplSettingUnread, FilesTexts.OplLoadoutTooOld, FilesTexts.OplElsewhere })
        {
            var art = new BayQueueResult(Game(), BayInstallOutcome.Installed, "x") { ArtworkMissing = true, ArtworkWhy = "Its artwork wasn't sent: " + why, ArtworkWaitsForOpl = true };
            var both = art with { CardLeftOut = new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.None, "Its memory card could not be made: " + why) };
            foreach (var results in new BayQueueResult[][] { [art], [art, art], [both], [both, both], [both, art] })
            {
                var said = InstallQueueSummary.Installed(results, ps2);
                Fits(Beside(PageStatus.Ok(said.Headline, said.Detail).Link), ps2.Finished(said.Detail, said.Play));
            }

            var mine = OwnPictureTexts.Missed(OplArtKind.Screenshot2, PictureMiss.Else, null, "Send to PS2", Host, 0, why).Detail;
            Fits(Beside(PageStatus.Warn("x", mine).Link), mine);
        }

        foreach (var copy in Enum.GetValues<Loadout.Discs.CopyOnPc>())
        {
            var busy = Loadout.Discs.BackupTexts.NotInstalled("Loadout Bay is changing OPL's partition. Try again when it's done.", BayInstallOutcome.Failed, ps2, copy);
            Assert.Equal(FilesTexts.OplWatchLink, PageStatus.Warn("x", busy).Link);
            Fits(Beside(FilesTexts.OplWatchLink), busy);
        }
    }, Scalings);

    // What became of a person's own picture: beside the link to the cards where OPL's partition is full, beside Eject once it is on a drive.
    [Fact]
    public Task WhatBecameOfAnOwnPictureFits() => Ui.AtEach(() =>
    {
        var beside = Panel - 52 - (WidthOf(CardTexts.OpenMemoryCards) * 1.1) - 30 - 40;
        const string Drive = Label + " (E:)", Title = "Pokémon Colosseum: The Long Way Home, Special Edition";
        foreach (var kind in OplArtCatalog.Kinds)
        {
            Fits(Plain, OwnPictureTexts.Sent(kind, Title, null).Detail);
            var full = OwnPictureTexts.NotKeptFirst("the drive", "There's no room on C:.");
            Fits(Plain, OwnPictureTexts.Missed(kind, PictureMiss.NotCopiedFirst, Drive, "Copy to E:", Host, 0, full).Detail);
            Fits(Plain, OwnPictureTexts.Missed(kind, PictureMiss.Else, null, "Send to PS2", Host, 0, OwnPictureTexts.NotWritten).Detail);
            Fits(BesideEjectButton, OwnPictureTexts.Sent(kind, Title, Drive).Detail);
            Fits(Plain, OwnPictureTexts.TakenAway(kind, Title, downloaded: false).Detail);
            Fits(BesideEjectButton, OwnPictureTexts.TakenAway(kind, Title, downloaded: true).Detail);
            foreach (var miss in Enum.GetValues<PictureMiss>().Where(miss => miss != PictureMiss.Else))
            {
                var room = miss == PictureMiss.NoRoom ? beside : Plain;
                foreach (var (drive, send) in new[] { (null, "Send to PS2"), (Drive, "Copy to E:") })
                {
                    Fits(room, OwnPictureTexts.Missed(kind, miss, drive, send, Host, 555L << 10, string.Empty).Detail);
                    Fits(room, OwnPictureTexts.TakenAwayHereOnly(kind, true, miss, drive, send, Host, 555L << 10, string.Empty).Detail);
                    Fits(room, OwnPictureTexts.TakenAwayHereOnly(kind, false, miss, drive, send, Host, 555L << 10, string.Empty).Detail);
                }
            }
        }

        Fits(Plain, OwnPictureTexts.ToInstall);
    }, Scalings);

    // Beside "Make OPL's partition bigger…", the longest link there is, the panel has a third line in the smallest window: the other way to make room, or the
    // next step, stands at the end of these. A little wider, two are enough for all but the longest.
    [Fact]
    public Task WhatHadNoRoomInOplsPartitionFits() => Ui.AtEach(async () =>
    {
        const string Nothing = " Nothing on the PS2 changed.";
        const string See = "Open the game list in OPL to see them.";
        var room = new BayUpgradeRoom(3_984_588, 4_404_019);
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=3984588\n");
        var plan = Loadout.Apps.AppInstaller.Plan([], info, Loadout.Apps.KnownApps.Nhddl, "NHDDL", 12_345_678, false);
        var card = CardTexts.InstallNoRoomForCard(8, new OplCardsInUse(1, AllUsed: false), false, bigger: true);
        var left = new InstallCardLeft(InstallCardWhy.NoRoom, InstallCardHas.None, card) { SizeMb = 8, Room = card, Grows = card };
        var results = Enumerable.Range(0, 45).Select(_ => new BayQueueResult(new QueuePreviewItem { SourceFile = "g.iso", DetectedTitle = "G", Status = QueueItemStatus.Ready }, BayInstallOutcome.Installed, "x")
        {
            CardLeftOut = left, ArtworkMissing = true, ArtworkNoRoom = 40_000,
        }).ToList();
        string[] said =
        [
            ArtworkTexts.Sent("the PS2", "Sent", 700, 1200, 872, 0, 0, 500, See, full: 500, bigger: true).Detail,
            InstallQueueSummary.Installed(results, InstallTarget.Ps2(Host), bigger: true).Detail,
            Loadout.Updates.BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(2, false) }, "0.12.0-dev.372", bigger: true).Detail,
            Loadout.Apps.AppsPage.DoesntFit("NHDDL", plan, bigger: true).Detail + Nothing,
            Loadout.Apps.AppsPage.DoesntFitWithBay("OPL 1.2 beta", 16_500_000, 13_250_000, bigger: true).Detail + Nothing,
            Loadout.Apps.AppsPage.BayDoesntFit(4_720_000, 2_831_155, bigger: true).Detail + Nothing,
            Loadout.Files.FilesTexts.NoRoomOnPs2(new Loadout.Files.Place(Loadout.Files.PlaceKind.Partition, "+OPL"), false, 48L << 20, 12_800_000, 4_800_000, replaces: false, opl: true).Detail,
            OwnPictureTexts.Missed(OplArtCatalog.Kinds[0], PictureMiss.NoRoom, null, "Send to PS2", Host, 555L << 10, string.Empty).Detail,
        ];
        using var themes = new AppThemes();
        var way = new OplWay(1, null);
        var panel = new StatusPanel();
        TextOptions.SetTextFormattingMode(panel, TextFormattingMode.Display);
        var page = Ui.At(new Grid { Children = { panel } });
        foreach (var text in said)
        {
            Assert.True(LinesIn(Beside(Loadout.Files.FilesTexts.MakeOplBigger), text) <= 3, $"{LinesIn(Beside(Loadout.Files.FilesTexts.MakeOplBigger), text)} lines: {text}");

            // The panel gives that line only where the text needs it, and only beside this link.
            panel.Status = PageStatus.Warn("OPL's partition is full", text).WithWay(way);
            await LayOut(Panel);
            Assert.Equal(LinesIn(Beside(Loadout.Files.FilesTexts.MakeOplBigger), text) == 3, panel.HasThirdLine);
            Assert.Equal(panel.HasThirdLine ? 102 : panel.DetailWraps ? 84 : 64, panel.ActualHeight);
            panel.Status = PageStatus.Warn("OPL's partition is full", text);
            await LayOut(Panel);
            Assert.False(panel.HasThirdLine);

            // As long as that one, and another's: two lines, and the rest in the tooltip, as on every page before.
            panel.Status = PageStatus.Warn("OPL's partition is full", text) with { Link = Loadout.Files.FilesTexts.MakeOplBigger };
            await LayOut(Panel);
            Assert.False(panel.HasThirdLine);
        }

        async Task LayOut(double width)
        {
            page.Measure(new Size(width, 200));
            page.Arrange(new Rect(0, 0, width, 200));
            page.UpdateLayout();
            await Ui.Idle();
            page.UpdateLayout();
        }
    }, Scalings);

    // Loadout Bay takes the connection and doesn't answer: what to do is long, and its end, when the PS2 may be switched off, is what nobody may miss. It has
    // a third line on every page, whatever the page adds to it, and beside a news' button.
    [Fact]
    public Task WhatToDoWithASilentLoadoutBayIsNeverCut() => Ui.AtEach(async () =>
    {
        var silent = new LoadoutBayException(BaySearch.OnButSilent) { TimedOut = true, NoAnswer = true, OnButSilent = true };
        var readAt = new DateTimeOffset(2026, 12, 26, 20, 48, 0, TimeSpan.Zero);
        var back = new CardNewsLink(CardNewsLinkKind.PutBack, "Put them back") { Saves = [("BASLUS-20312", "1"), ("BASLUS-21005", "2")] };
        (string Text, string Link)[] said =
        [
            (silent.Message, string.Empty), (silent.Message + " The list is from before.", string.Empty), (SetupTexts.ReadFailed(silent, readAt).Detail, string.Empty),
            (PageStatus.BayReason(silent), string.Empty), (FilesTexts.OplNotRead(silent.Message).Detail, string.Empty), (CardTexts.CardNotRead("OPL's card for Kingdom Hearts II", silent), string.Empty),
            (CardTexts.NotPutBack(back, new CardNews(CardNewsKind.Error, "x", "y"), silent).Detail, back.Label),
            (CardTexts.NotPutBack(back with { Others = [("Kingdom Hearts II", true)] }, new CardNews(CardNewsKind.Error, "x", "y"), silent).Detail, back.Label),
            (OwnPictureTexts.Missed(OplArtKind.Screenshot2, PictureMiss.Else, null, "Send to PS2", Host, 0, PageStatus.BayReason(silent)).Detail, string.Empty),
            (FilesTexts.OplBayNotUpdated("OPL's partition is 1 GB now", silent.Message).Detail, string.Empty), (FilesTexts.NotChecked("BOOT.ELF", silent.Message).Detail, FilesTexts.CheckIt),
            (CardTexts.CardNotBack("OPL's card for Kingdom Hearts II", silent.Message).Detail, CardTexts.PutItBackLink),
        ];
        var copies = Enum.GetValues<Loadout.Discs.CopyOnPc>().Select(copy => Loadout.Discs.BackupTexts.NotInstalled(silent.Message, null, InstallTarget.Ps2(Host), copy)).ToList();
        Assert.All(copies, text => Assert.True(BaySearch.SaysOnButSilent(text) && LinesIn(BesideDetails, text) <= 3, $"{LinesIn(BesideDetails, text)} lines: {text}"));
        using var themes = new AppThemes();
        var panel = new StatusPanel();
        TextOptions.SetTextFormattingMode(panel, TextFormattingMode.Display);
        var page = Ui.At(new Grid { Children = { panel } });
        foreach (var (text, link) in said)
        {
            Assert.True(BaySearch.SaysOnButSilent(text), text);
            var lines = LinesIn(link.Length == 0 ? Plain : Beside(link), text);
            Assert.True(lines <= 3, lines + " lines: " + text);
            panel.Status = PageStatus.Error("Loadout Bay doesn't answer", text) with { Link = link };
            page.Measure(new Size(Panel, 200));
            page.Arrange(new Rect(0, 0, Panel, 200));
            page.UpdateLayout();
            await Ui.Idle();
            page.UpdateLayout();

            // The panel's own width for it, which the link's real one decides.
            lines = LinesIn(((TextBlock)panel.Template.FindName("PART_Detail", panel)).ActualWidth, text);
            Assert.True(lines is 2 or 3, lines + " lines in the panel: " + text);
            Assert.Equal((lines == 3, lines == 3 ? 102 : 84), (panel.HasThirdLine, (int)panel.ActualHeight));
        }
    }, Scalings);

    // What a Connect found, on a disk whose games end before a limit too, and why Loadout Bay wasn't updated, beside the link to the cards.
    [Fact]
    public Task WhatAConnectSaysFits() => Ui.AtEach(() =>
    {
        Fits(Plain, Loadout.Library.GamesTexts.ConnectedDetail("0.12.0-dev.354", new BayDiskLimit(BayDiskLimit.SonySectors, true, false)));
        var room = new BayUpgradeRoom(3_984_588, 4_404_019);
        var beside = Panel - 52 - (WidthOf(CardTexts.OpenMemoryCards) * 1.1) - 30 - 40;
        Fits(beside, Loadout.Updates.BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(2, false) }).Detail);
        Fits(Plain, Loadout.Updates.BayUpdateTexts.NoRoom(room).Detail);
        Fits(Beside(Loadout.Files.FilesTexts.OpenFiles), Loadout.Updates.BayUpdateTexts.OldIsFull("+OPL"));
        Fits(Plain, BaySearch.NoAnswerAtStart(Host));
    }, Scalings);

    // After Send to PS2, one line: what to do next, what was there and what nobody has. More comes only when there is more to do.
    [Fact]
    public Task WhatASendSaysFits() => Ui.AtEach(() =>
    {
        const string See = "Open the game list in OPL to see them.";
        var usual = ArtworkTexts.Sent("the PS2", "Sent", 900, 900, 872, 0, 240, 0, See).Detail;
        Assert.Equal(See + " 872 were there already. 240 games have none online.", usual);
        Assert.Equal(1, LinesIn(Plain, usual));
        Fits(Plain, ArtworkTexts.Sent("the PS2", "Sent", 900, 900, 872, 240, 240, 0, See).Detail);
        Fits(Plain, ArtworkTexts.Sent("the PS2", "Sent", 900, 900, 872, 240, 240, 0, OwnPictureTexts.CoverArtOff).Detail);
        Fits(Plain, ArtworkTexts.Sent("the PS2", "Sent", 900, 900, 872, 240, 240, 0, OwnPictureTexts.See([OplArtKind.Background], drive: false)).Detail);
        Fits(BesideEjectButton, ArtworkTexts.Sent("MY PASSPORT (E:)", "Copied", 900, 900, 872, 240, 240, 0, See).Detail);
    }, Scalings);

    // A status panel judges by the way the window draws its text, which in the app's type is some pixels wider than the plain measure: a line a little
    // too long gets its second line, and is never cut at its end. Its figures are all of one width there, a 1 as wide as a 4.
    [Theory]
    [InlineData("Open the game list in OPL to see them. 72 pictures were there already and were kept. 2 games have none online.")]
    [InlineData("1,111 MB of 4,417 MB, 11.7 MB/s, 11 min 11 s left. Game 11 of 21; 1 was there already.")]
    public Task ALineALittleTooLongWraps(string line) => Ui.AtEach(async () =>
    {
        using var themes = new AppThemes();
        var panel = new StatusPanel { Status = PageStatus.Ok("Sent 12 of 12 pictures", line) };
        TextOptions.SetTextFormattingMode(panel, TextFormattingMode.Display);
        var page = Ui.At(new Grid { Children = { panel } });
        await LayOut(900);
        Assert.False(panel.DetailWraps);

        // The room of the line at which it just fits; the panel has 72 beside it.
        var fits = WidthOf(line);
        await LayOut(fits + 72 + 1);
        Assert.False(panel.DetailWraps);
        for (var less = 1; less <= 41; less += 4)
        {
            await LayOut(fits + 72 - less);
            Assert.True(panel.DetailWraps, less + " px too long and cut: " + line);
        }

        async Task LayOut(double width)
        {
            page.Measure(new Size(width, 100));
            page.Arrange(new Rect(0, 0, width, 100));
            page.UpdateLayout();
            await Ui.Idle();
        }
    }, Scalings);

    // Install's six columns at the smallest window, with the longest names a dump has: none is scrolled away, and Detail has room to be read.
    [Fact]
    public Task TheQueueFitsTheSmallestWindow() => Ui.AtEach(() =>
    {
        using var themes = new AppThemes();
        var longest = new QueuePreviewItem
        {
            SourceFile = @"C:\Games\Baldur's Gate - Dark Alliance II (Europe) (En,Fr,De,Es,It) (v2.00).iso",
            DiscId = "SLUS-20005",
            DetectedTitle = "Shin Megami Tensei: Persona 3 FES: The Journey and The Answer",
            Layer0Sectors = 2_000_000,
            Layer1Sectors = 2_100_000,
            Detail = "Loadout found no PS2 game in this file.",
        };
        var statuses = Enum.GetValues<QueueItemStatus>().Select(status => (longest with { Status = status }).StatusLabel).ToList();
        var specs = new List<ColumnSpec>();
        var ids = new List<string>();
        foreach (Match column in Regex.Matches(QueueTable(), @"<GridViewColumn (?<all>[^>]*)>"))
        {
            string? Of(string name) => Regex.Match(column.Groups["all"].Value, name + @"=""(?<value>[^""]*)""") is { Success: true } found ? found.Groups["value"].Value : null;
            if (Of("HiddenAtFirst") is not null)
            {
                continue;
            }

            var id = Of("TableColumns.Id")!;
            var path = Of("MeasurePath") ?? Regex.Match(Of("DisplayMemberBinding")!, @"\w+(?=\}$)").Value;
            var texts = id == "status" ? statuses.Select(status => status.ToUpperInvariant()) : [(string)typeof(QueuePreviewItem).GetProperty(path)!.GetValue(longest)!];
            var header = Wide("Text.Label", Of("Header")!.ToUpperInvariant()) + 25;
            var cells = texts.Max(text => Wide(id == "status" ? "Text.Label" : "Text.Cell", text)) + (id == "status" ? TableColumns.ChipPadding : 0) + 12;
            var min = Math.Max(double.Parse(Of("MinWidth")!, CultureInfo.InvariantCulture), Math.Ceiling(header) + 1);
            specs.Add(new ColumnSpec(
                Math.Ceiling(Math.Max(header, cells)) + 1, min, double.Parse(Of("MaxAutoWidth")!, CultureInfo.InvariantCulture), 0, 0,
                Fill: id == "detail", GivesWay: id == "detail" ? QueueTable().Contains("FillGivesWay=\"True\"", StringComparison.Ordinal) : Of("GivesWay") == "True"));
            ids.Add(id);
        }

        Assert.Equal("source discId title size status detail", string.Join(' ', ids));

        // The page at 960 pixels, inside the table's edge, beside a scroll bar for many files.
        const double Table = Panel - 2 - 12;
        var widths = ColumnFit.Compute(specs, Table, FitMode.Exact).Widths;
        Assert.True(widths.Sum() + ColumnFit.RowSlack <= Table, $"{widths.Sum():0} px of columns in {Table:0}: {string.Join(' ', widths.Select(width => width.ToString("0", CultureInfo.InvariantCulture)))}");
        Assert.True(widths[^1] >= 140, $"Detail has {widths[^1]:0} px.");

        // With a wide window every one of them is whole.
        Assert.Equal(specs.Select(spec => Math.Max(spec.MinWidth, Math.Min(spec.Natural, spec.MaxAutoWidth))).SkipLast(1), ColumnFit.Compute(specs, 1700, FitMode.Exact).Widths.SkipLast(1));
    }, Scalings);

    // The closed box of a picker cuts a text that is too long at a word, with "…", never in the middle of a figure.
    [Fact]
    public Task APickerCutsAtAWord() => Ui.AtEach(() =>
    {
        using var themes = new AppThemes();
        var box = new ComboBox { ItemsSource = new[] { "Memory card 2 · 6 MB free", CardTexts.TargetOption("Baldur's Gate - Dark Alliance 2", "OPL's card on the PS2", 8012) }, SelectedIndex = 1 };
        var page = Ui.At(new Grid { Children = { box } });
        var text = Shown(400);
        Assert.Equal(TextTrimming.WordEllipsis, text.TextTrimming);
        Assert.True(text.ActualWidth <= 400 - 32);
        box.SelectedIndex = 0;
        Assert.Equal("Memory card 2 · 6 MB free", Shown(400).Text);

        TextBlock Shown(double width)
        {
            page.Measure(new Size(width, 100));
            page.Arrange(new Rect(0, 0, width, page.DesiredSize.Height));
            page.UpdateLayout();
            return Assert.Single(Texts(box));
        }

        static IEnumerable<TextBlock> Texts(DependencyObject under) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(under)).Select(i => VisualTreeHelper.GetChild(under, i))
            .SelectMany(child => child is TextBlock text ? [text] : Texts(child));
    }, Scalings);

    // Whatever else is cut short some day, this is what the measure says of a line that doesn't fit.
    [Fact]
    public Task ALineTooLongIsSeen() => Ui.AtEach(() =>
    {
        Assert.Equal(1, LinesIn(Plain, "Done."));
        Assert.Equal(3, LinesIn(BesideSettings, string.Concat(Enumerable.Repeat("Is the PS2 on, with Loadout Bay's screen on the TV? ", 4)).Trim()));
        Assert.InRange(BesideSettings, 475, 495);
    }, Scalings);

    private static double Wide(string style, string text)
    {
        var block = new TextBlock { Style = (Style)Application.Current.FindResource(style), Text = text };
        TextOptions.SetTextFormattingMode(block, TextFormattingMode.Display);
        Ui.At(block).Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    // The queue's table, as the window has it.
    private static string QueueTable()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var window = File.ReadAllText(Path.Combine(root.FullName, "src", "Loadout.App", "Views", "MainWindow.xaml"));
        var from = window.IndexOf("TableColumns.Key=\"queue\"", StringComparison.Ordinal);
        return window[from..window.IndexOf("</ListView>", from, StringComparison.Ordinal)];
    }

    private static InstallSaid Said(InstallTarget target, int games, int withoutArtwork) => InstallQueueSummary.Installed(
        [.. Enumerable.Range(0, games).Select(i => new BayQueueResult(Game(), BayInstallOutcome.Installed, "x") { ArtworkMissing = i < withoutArtwork, ArtworkWhy = i < withoutArtwork ? "No artwork: is this PC on the internet?" : null })], target);

    private static QueuePreviewItem Game() => new() { SourceFile = "game.iso", Status = QueueItemStatus.Ready };

    private static void Fits(double width, string text) => Assert.True(LinesIn(width, text) <= 2, $"{LinesIn(width, text)} lines at {width:0} px: {text}");

    private static int LinesIn(double width, string text)
    {
        var block = Block(text);
        block.TextWrapping = TextWrapping.Wrap;
        block.Measure(new Size(width, double.PositiveInfinity));
        return (int)Math.Round(block.DesiredSize.Height / block.LineHeight);
    }

    /// <summary>The width of a line in the app's type, at another size than the detail's 13 pixels too.</summary>
    internal static double WidthOf(string text, double size = 13)
    {
        var block = Block(text);
        block.FontSize = size;
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    // Type.xaml's Text.Detail, with the panel's own figures and the window's way of drawing; the font from its file, so by nothing of
    // what is tested.
    private static TextBlock Block(string text)
    {
        var block = new TextBlock
        {
            FontFamily = Barlow,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            LineHeight = 18,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Text = Loadout.Core.UserFacingText.KeepUnitsWhole(text),
        };
        TextOptions.SetTextFormattingMode(block, TextFormattingMode.Display);
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return Ui.At(block);
    }

    private static readonly FontFamily Barlow = Loaded();

    private static FontFamily Loaded()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var fonts = Path.Combine(root.FullName, "src", "Loadout.App", "Assets", "Fonts");
        Assert.True(File.Exists(Path.Combine(fonts, "Barlow-Medium.ttf")), "The app's font isn't in " + fonts + ".");
        return new FontFamily(new Uri(fonts + "\\"), "./#Barlow");
    }
}
