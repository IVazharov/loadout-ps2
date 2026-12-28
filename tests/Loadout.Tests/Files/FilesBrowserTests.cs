using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>What the Files tab reads and when (<see cref="FilesBrowser"/>), on a window's thread as the App has it, against a fake PS2.</summary>
public sealed partial class FilesBrowserTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new(new BayFreeSpace(1_953_525_168, 1_000_000_000));
    private readonly FakeClock _clock = new();
    private readonly FilesPutRights _putRights;
    private readonly FilesBrowser _files;
    private readonly List<string> _hosts = [];
    private readonly List<CardNews> _said = [];
    private readonly List<Exception> _unexpected = [];
    private LoadoutBayException? _connectFails;
    private int _left;

    public FilesBrowserTests()
    {
        _rig.Bay.Partitions = [new("__mbr", 128, FakePartitionKind.Mbr), new("__system", 256), new("+OPL", 1024), new("+MEDIA", 1024), new("PP.HDL.Game", 1024, FakePartitionKind.Game)];
        _rig.Bay.Verdicts = path => path.StartsWith("hdd0:__system", StringComparison.Ordinal) ? new(BayPathClass.Never, "Kept.") : new(BayPathClass.Free, string.Empty);
        foreach (var root in new[] { "hdd0:+OPL", "hdd0:+MEDIA" })
        {
            _rig.Bay.PlaceSpaces[root] = new(1L << 30, 1L << 29, 8192, true, 0);
        }

        _rig.Put("mass0:/APPS/BOOT.ELF");
        _rig.Put("mass0:/APPS/CFG/a.cfg");
        _rig.Put("mass0:/film.mkv", 500);
        _rig.Put("hdd0:+OPL/ART/cover.png");
        _rig.Put("hdd0:+MEDIA/song.mp3");
        _rig.Put("hdd0:__system/kept.bin");
        _rig.Bay.PathFolders.Add("hdd0:+MEDIA");
        _rig.Bay.PathFolders.Add("hdd0:__system");
        _putRights = new FilesPutRights(_rig.Turn, (_, ct) => _rig.ConnectAsync(ct), _rig.Records, _rig.Copies, _rig.Log);
        _files = new FilesBrowser(
            _rig.Turn,
            (host, ct) =>
            {
                _hosts.Add(host);
                return _connectFails is { } fails ? Task.FromException<LoadoutBayClient>(fails) : _rig.ConnectAsync(ct);
            },
            _rig.Copies, _putRights, _rig.Log, "0.12.0", clock: _clock);
        _files.FolderSaid += (_, news) => _said.Add(news);
        _files.ListSaid += (_, news) => _said.Add(news);
        _files.Unexpected += (_, ex) => _unexpected.Add(ex);
        _files.Left += (_, _) => _left++;
    }

    public void Dispose()
    {
        Assert.Empty(_unexpected);
        _files.Dispose();
        _rig.Dispose();
    }

    private static async Task RunAsync(Func<Task> test)
    {
        using var window = new OneThread();
        await window.Run(test).WaitAsync(Limit);
    }

    private static async Task Until(Func<bool> there)
    {
        for (var i = 0; !there(); i++)
        {
            Assert.True(i < 1500, "It never came.");
            await Task.Delay(5);
        }
    }

    private FilesContext Context(string? consoleInfo = null, bool stick = true) => new(Snapshot(consoleInfo ?? _rig.Bay.ConsoleInfo) with { Stick = stick }, null, null);

    private string[] Names => [.. _files.Pane.Rows.Select(row => row.Name)];

    private bool ShowsFolder(string inner) => _files.Pane.Rows.Count > 0 && Inner == inner;

    private string Inner => _files.Pane.Crumbs.Count == 0 ? "?" : _files.Pane.Crumbs[^1].Inner;

    private PlaceRow Row(string name) => _files.Places.Single(row => row.Name == name);

    private int Listed(string path) => _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathBrowse && request.Path == path);

    private bool RoomsAreRead => _files.Places.All(row => !row.Detail.Contains(FilesTexts.Reading, StringComparison.Ordinal)) && _rig.Turn.Holder is null;

    // Connected with the tab shown, the stick open and every room read.
    private async Task OpenedAsync(FilesContext? context = null)
    {
        _files.Show(true);
        _files.ShowRead(context ?? Context());
        await Until(() => ShowsFolder(string.Empty) && RoomsAreRead);
    }

    // ---- When it reads ----

    [Fact]
    public Task NothingIsReadUntilTheTabIsShown() => RunAsync(async () =>
    {
        _files.ShowRead(Context());
        await Task.Delay(50);
        Assert.Empty(_hosts);
        _files.Show(true);
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["APPS", "film.mkv"], Names);
        Assert.Equal("USB stick in the PS2", _files.ShownRow!.Name);
    });

    [Fact]
    public Task TheTabShownAgainReadsNothingAgain() => RunAsync(async () =>
    {
        await OpenedAsync();
        var connections = _hosts.Count;
        _files.Show(false);
        _files.Show(true);
        await Task.Delay(50);
        Assert.Equal(connections, _hosts.Count);
    });

    [Fact]
    public Task TheFolderShowsBeforeTheRoomsAreRead() => RunAsync(async () =>
    {
        using var counts = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPlaceSpace)
            {
                counts.Wait(Limit);
            }
        };
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(FilesTexts.Reading, Row("USB stick in the PS2").Detail);
        Assert.Contains(_files.Places, row => row.Name == "+MEDIA");
        counts.Set();
        await Until(() => RoomsAreRead);
        Assert.EndsWith("free", Row("USB stick in the PS2").Detail, StringComparison.Ordinal);
        Assert.Contains("free of", _files.Pane.Room, StringComparison.Ordinal);
    });

    // The stick's first count may take a minute: a click meanwhile has its folder at once, and the count goes on after it.
    [Fact]
    public Task AFolderOpenedWhileTheRoomsAreReadGoesFirst() => RunAsync(async () =>
    {
        var asked = 0;
        using var opened = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPlaceSpace && path == "mass0:/" && Interlocked.Increment(ref asked) == 1)
            {
                opened.Wait(Limit);
            }
        };
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => asked == 1);
        _files.Open("APPS");
        opened.Set();
        await Until(() => ShowsFolder("APPS"));
        await Until(() => RoomsAreRead);
        Assert.Equal(2, asked);
        Assert.Equal(1, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPlaceSpace && request.Path == "hdd0:+MEDIA"));
    });

    // A backup of saves may take minutes: it gives way to the rooms, which a person sees come, as to the look for changes cut short.
    [Fact]
    public async Task TheAutomaticBackupGivesWayToTheRooms()
    {
        var turn = new BayTurn();
        using var backup = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        var rooms = turn.TakeInBackgroundAsync(BayUse.Files, CancellationToken.None);
        Assert.True(backup.Wanted.IsCancellationRequested);
        backup.Dispose();
        using var held = await rooms;
        _ = turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        Assert.False(held.Wanted.IsCancellationRequested);
        _ = turn.TakeInBackgroundAsync(BayUse.FilesLook, CancellationToken.None);
        Assert.True(held.Wanted.IsCancellationRequested);
    }

    // ---- Which folder shows ----

    [Fact]
    public Task TheLastClickWins() => RunAsync(async () =>
    {
        await OpenedAsync();
        using var first = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathBrowse && path == "mass0:/APPS")
            {
                first.Wait(Limit);
            }
        };
        _files.Open("APPS");
        Assert.Empty(Names);
        Assert.All(_files.Actions.Buttons, button => Assert.False(button.IsEnabled));
        _files.Open(Row("+MEDIA"));
        _files.Open(Row("+OPL"));
        Assert.Equal("+OPL", _files.ShownRow!.Name);
        first.Set();
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["ART"], Names);
        await Task.Delay(100);
        Assert.Equal(["ART"], Names);
        Assert.Equal(0, Listed("hdd0:+MEDIA"));
    });

    [Fact]
    public Task APlacePassedWithTheArrowKeysIsNeverRead() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(Row("+OPL"), byKey: true);
        _files.Open(Row("+MEDIA"), byKey: true);
        await Task.Delay(50);
        Assert.Equal((0, 0), (Listed("hdd0:+OPL"), Listed("hdd0:+MEDIA")));
        Assert.Equal("+MEDIA", _files.ShownRow!.Name);
        _clock.Advance(FilesBrowser.KeyWait);
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["song.mp3"], Names);
        Assert.Equal(0, Listed("hdd0:+OPL"));
    });

    [Fact]
    public Task UpSelectsTheFolderLeftAndEndsAtTheTop() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(_files.Pane.Rows[0]);
        await Until(() => ShowsFolder("APPS"));
        _files.Open(_files.Pane.Rows[0]);
        await Until(() => ShowsFolder("APPS/CFG"));
        _files.Up();
        await Until(() => ShowsFolder("APPS"));
        Assert.Equal(["CFG"], _files.Selected);
        Assert.Contains("1 of 2 selected", _files.Footer, StringComparison.Ordinal);
        _files.Open("APPS/CFG");
        await Until(() => ShowsFolder("APPS/CFG"));
        Assert.Empty(_files.Selected);
        _files.Open(string.Empty);
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(["APPS"], _files.Selected);
        var connections = _hosts.Count;
        _files.Up();
        Assert.Equal("This is the top folder of the USB stick.", _files.Footer);
        Assert.Equal(connections, _hosts.Count);
        _files.Select(["film.mkv"]);
        Assert.StartsWith("1 of 2 selected", _files.Footer, StringComparison.Ordinal);
    });

    [Fact]
    public Task AFileSaysWhyItDoesntOpen() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(_files.Pane.Rows[1]);
        Assert.Equal("To open film.mkv, copy it to this PC first.", _files.Footer);
        Assert.Equal(["APPS", "film.mkv"], Names);
    });

    [Fact]
    public Task OneOfThePs2sOwnPartitionsShowsInItsRowAlsoFolded() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Fold(true);
        _files.Open(Row("__system"));
        await Until(() => ShowsFolder(string.Empty) && Names is ["kept.bin"]);
        Assert.Equal("__system", _files.ShownRow!.Name);
        _files.Fold(false);
        Assert.Equal(PlaceRowKind.OwnPartitions, _files.ShownRow!.Kind);
        Assert.Equal(["kept.bin"], Names);
    });

    [Fact]
    public Task TheRowsThatShowNothingLeaveTheFolder() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(_files.Places.Single(row => row.Kind == PlaceRowKind.Games));
        Assert.Equal(["APPS", "film.mkv"], Names);
        Assert.Equal(0, _left);
    });

    // ---- A Connect, a save of another tab, another PS2 ----

    [Fact]
    public Task AConnectReadsAgainAndComesBackToTheFolderAndWhatWasSelected() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open("APPS");
        await Until(() => ShowsFolder("APPS"));
        _files.Select(["BOOT.ELF"]);
        _rig.Put("mass0:/APPS/NEW.ELF");
        _files.PageReads();
        _files.ShowRead(Context());
        Assert.Empty(Names);
        _files.PageReadEnded();
        await Until(() => ShowsFolder("APPS"));
        Assert.Equal(["CFG", "BOOT.ELF", "NEW.ELF"], Names);
        Assert.Equal(["BOOT.ELF"], _files.Selected);
        Assert.Empty(_said);

        // A file gone since isn't selected any more.
        _rig.Bay.PathFiles.Remove("mass0:/APPS/BOOT.ELF");
        _files.ShowRead(Context());
        await Until(() => ShowsFolder("APPS"));
        Assert.Empty(_files.Selected);
    });

    [Fact]
    public Task AFolderGoneSinceIsToldAndTheOneAboveItShows() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open("APPS/CFG");
        await Until(() => ShowsFolder("APPS/CFG"));
        _rig.Bay.PathFiles.Remove("mass0:/APPS/CFG/a.cfg", out _);
        _rig.Bay.PathFolders.Remove("mass0:/APPS/CFG");
        _files.ShowRead(Context());
        await Until(() => ShowsFolder("APPS"));
        Assert.Equal("That folder isn't on the PS2 any more", Assert.Single(_said).Headline);
        Assert.Equal(2, _left + 1);
    });

    [Fact]
    public Task APartitionGoneSinceSaysSo() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open(Row("+MEDIA"));
        await Until(() => ShowsFolder(string.Empty));
        _rig.Bay.Partitions!.RemoveAll(partition => partition.Name == "+MEDIA");
        _files.ShowRead(Context());
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal("+MEDIA isn't on the PS2 any more", _files.Pane.Card!.Headline);
        Assert.Null(_files.ShownRow);
    });

    // Another PS2 has no folder of the last one's, and nobody is told of one gone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnotherPs2OpensItsOwnTop(bool disconnected) => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open("APPS/CFG");
        await Until(() => ShowsFolder("APPS/CFG"));
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        var another = Context();
        if (disconnected)
        {
            _files.ShowNoRead(NoFolder.NotConnected);
        }

        // The Memory cards tab hears of the page's read first.
        var changed = 0;
        _files.Changed += (_, _) => changed++;
        _files.Knows(another);
        Assert.Equal(0, changed);
        _files.ShowRead(another);
        await Until(() => ShowsFolder(string.Empty));
        Assert.Empty(_said);
        Assert.Empty(_files.Selected);
    });

    // The page's own Connect came to nothing: the PS2 was off for a moment. What it stopped is read after all, never "Reading…" for good.
    [Fact]
    public Task WhatAConnectWithoutAnAnswerStoppedIsReadAfterIt() => RunAsync(async () =>
    {
        _files.Show(true);
        _files.ShowRead(Context());
        _files.PageReads();
        await Task.Delay(50);
        Assert.Empty(Names);
        _files.PageReadEnded();
        await Until(() => ShowsFolder(string.Empty) && RoomsAreRead);

        _files.Open("APPS");
        _files.PageReads();
        await Task.Delay(50);
        Assert.Empty(Names);
        _files.PageReadEnded();
        await Until(() => ShowsFolder("APPS"));
    });

    [Fact]
    public Task WithoutAReadTheCardSaysWhyAndNothingConnects() => RunAsync(async () =>
    {
        await OpenedAsync();
        var connections = _hosts.Count;
        _files.ShowNoRead(NoFolder.NotConnected);
        _files.Show(false);
        _files.Show(true);
        await Task.Delay(50);
        Assert.Equal("Connect to see the PS2's files", _files.Pane.Card!.Headline);
        Assert.Equal((0, connections), (_files.Places.Count, _hosts.Count));
        Assert.All(_files.Actions.Buttons, button => Assert.False(button.IsEnabled));
    });

    // ---- What fails ----

    [Fact]
    public Task APs2ThatGoesOffLeavesACardNotAWait() => RunAsync(async () =>
    {
        await OpenedAsync();
        _connectFails = new LoadoutBayException("The PS2 didn't answer.") { Unreachable = true };
        _files.Open("APPS");
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal("The connection to Loadout Bay was lost", _files.Pane.Card!.Headline);
        Assert.Equal(string.Empty, _files.Line);
        Assert.False(_files.CanCancel);
        Assert.Contains(_rig.Log.Recent, line => line.Contains("Loadout couldn't read APPS: The PS2 didn't answer.", StringComparison.Ordinal));

        // The way up is still there, and the folder too once the PS2 is.
        _connectFails = null;
        _files.Up();
        await Until(() => ShowsFolder(string.Empty));
    });

    [Fact]
    public Task PlacesThatCantBeReadAreACardAndAClickTriesAgain() => RunAsync(async () =>
    {
        _connectFails = new LoadoutBayException("The PS2 didn't answer.") { Unreachable = true };
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal("The connection to Loadout Bay was lost", _files.Pane.Card!.Headline);
        _connectFails = null;
        _files.Open(Row("USB stick in the PS2"));
        await Until(() => ShowsFolder(string.Empty));
        Assert.Contains(_files.Places, row => row.Name == "+OPL");
    });

    [Fact]
    public Task RoomsThatCantBeReadDontReadForEver() => RunAsync(async () =>
    {
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPlaceSpace)
            {
                _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
                throw new IOException("The PS2 went off.");
            }
        };
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty) && Row("USB stick in the PS2").Detail == FilesTexts.RoomNotRead);
        Assert.All(_files.Places, row => Assert.DoesNotContain(FilesTexts.Reading, row.Detail, StringComparison.Ordinal));
        Assert.Equal(["APPS", "film.mkv"], Names);
    });

    [Fact]
    public Task ALoadoutBayTooOldForTheTabOffersItsUpdate() => RunAsync(async () =>
    {
        _rig.Bay.KnowsPartList = false;
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => _files.TooOld);
        Assert.Equal("Update Loadout Bay to see the PS2's files", _files.Pane.Card!.Headline);
        Assert.Empty(_files.Places);
        _rig.Bay.KnowsPartList = true;
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty));
        Assert.False(_files.TooOld);
    });

    [Fact]
    public Task AStickPulledOutIsToldInItsRowToo() => RunAsync(async () =>
    {
        await OpenedAsync();
        _rig.Bay.PathListStatus = path => path.StartsWith("mass0:", StringComparison.Ordinal) ? BayWire.StatusNoDevice : 0;
        _rig.Bay.PlaceSpaces.Remove("mass0:/");
        _files.Open("APPS");
        await Until(() => _files.Pane.Card is not null && _files.Places[0].Dim);
        Assert.Equal("The USB stick isn't in the PS2 any more", _files.Pane.Card!.Headline);
        Assert.Equal(FilesTexts.NoStick, _files.Places[0].Detail);
    });

    // ---- Waiting, and Cancel ----

    [Fact]
    public Task AReadSaysSoOnlyOnceItLasts() => RunAsync(async () =>
    {
        await OpenedAsync();
        using var other = await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None);
        _files.Open("APPS");
        Assert.Equal((string.Empty, false), (_files.Line, _files.CanCancel));
        _clock.Advance(FilesBrowser.SaidAfter);
        await Until(() => _files.Line.Length > 0);
        Assert.Equal((FilesTexts.ReadingFolder, false), (_files.Line, _files.CanCancel));
        _clock.Advance(FilesBrowser.CancelAfter);
        await Until(() => _files.CanCancel && _files.Line != FilesTexts.ReadingFolder);
        Assert.Equal("Waiting for Loadout Bay. An install is using it.", _files.Line);
        other.Dispose();
        await Until(() => ShowsFolder("APPS"));
        Assert.Equal((string.Empty, false), (_files.Line, _files.CanCancel));
    });

    [Fact]
    public Task CancelStopsTheWaitAndTheNextClickReads() => RunAsync(async () =>
    {
        await OpenedAsync();
        using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
        {
            _files.Open("APPS");
            _files.Cancel();
            Assert.Equal("Reading the PS2's files was cancelled", _files.Pane.Card!.Headline);
            Assert.False(_files.CanCancel);
        }

        await Task.Delay(50);
        Assert.Equal(0, Listed("mass0:/APPS"));
        _files.Open(Row("USB stick in the PS2"));
        await Until(() => ShowsFolder(string.Empty));

        // And before the places are read at all.
        using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
        {
            _files.ShowRead(Context());
            _files.Cancel();
            Assert.NotNull(_files.Pane.Card);
        }

        // The tab left and shown again reads what it still owes.
        _files.Show(false);
        _files.Show(true);
        await Until(() => ShowsFolder(string.Empty));
        using (await _rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None))
        {
            _files.ShowRead(Context());
            _files.Cancel();
        }

        _files.Open(Row("USB stick in the PS2"));
        await Until(() => ShowsFolder(string.Empty));
    });

    // ---- The hard disk's list ----

    [Fact]
    public Task ADamagedListIsToldOnceWhileTheStickShows() => RunAsync(async () =>
    {
        _rig.Bay.PartListStatus = BayWire.StatusIo;
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        _files.Show(true);
        _files.ShowRead(Context());
        await Until(() => _said.Count > 0 && _files.CanCheckList && RoomsAreRead);
        _files.CheckList();
        await Until(() => _said.Count > 1);
        Assert.Equal("The hard disk's list of games needs a repair", _said[1].Headline);
        Assert.Equal(["APPS", "film.mkv"], Names);
        var row = _files.Places.Single(each => each.Kind == PlaceRowKind.DiskList);
        Assert.Equal("Its list needs a repair", row.Detail);
        _files.Open(row);
        Assert.Equal(("The hard disk's list of games needs a repair", row.Key), (_files.Pane.Card!.Headline, _files.ShownRow!.Key));

        // Repaired by a PC meanwhile, the partitions are there again, and the tab opens as at first.
        _rig.Bay.PartListStatus = 0;
        _rig.Bay.PartitionListState = BayPartitionListState.Whole;
        _files.ShowRead(Context());
        await Until(() => ShowsFolder(string.Empty));
        Assert.Contains(_files.Places, each => each.Name == "+OPL");
    });

    // ---- What another tab changed ----

    [Fact]
    public Task AJobOfTheMemoryCardsTabReadsTheFolderAgainOnceTheTabIsShown() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Select(["film.mkv"]);
        _files.Show(false);
        _rig.Put("mass0:/new.txt");
        _files.Touched();
        await Task.Delay(50);
        Assert.Equal(["APPS", "film.mkv"], Names);
        _files.Show(true);

        // What it showed stays until the new read is there.
        Assert.Equal(["APPS", "film.mkv"], Names);
        await Until(() => Names.Length == 3);
        Assert.Equal(["film.mkv"], _files.Selected);
        await Until(() => RoomsAreRead);
        Assert.Equal(2, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPlaceSpace && request.Path == "hdd0:+OPL"));
        Assert.Equal(1, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPlaceSpace && request.Path == "hdd0:+MEDIA"));
    });

    // ---- The rows, the buttons, the bar ----

    [Fact]
    public Task ASortStaysFromFolderToFolder() => RunAsync(async () =>
    {
        await OpenedAsync();
        _files.Open("APPS");
        await Until(() => ShowsFolder("APPS"));
        _files.SortBy(FileColumn.Name);
        Assert.Equal(new FolderSort(FileColumn.Name, true), _files.Pane.Sort);
        _files.Open(Row("+OPL"));
        await Until(() => ShowsFolder(string.Empty));
        Assert.Equal(new FolderSort(FileColumn.Name, true), _files.Pane.Sort);
    });

    [Fact]
    public Task RestoreWaitsForTheVersionsOfTheFileSelected() => RunAsync(async () =>
    {
        _rig.Put("mass0:/film.mkv.bak", 400);
        await OpenedAsync();
        _files.Select(["APPS"]);
        _files.Select(["film.mkv"]);
        var restore = _files.Actions.Buttons.Single(button => button.Command == FileCommand.Restore);
        Assert.Equal(FilesTexts.LooksForVersions, restore.Reason);
        await Task.Delay(30);
        _clock.Advance(TimeSpan.FromMilliseconds(150));
        await Until(() => _files.Actions.LooksFor is null);
        restore = _files.Actions.Buttons.Single(button => button.Command == FileCommand.Restore);
        Assert.NotEqual(FilesTexts.LooksForVersions, restore.Reason);
        _files.Busy = true;
        Assert.All(_files.Actions.Buttons, button => Assert.False(button.IsEnabled));
        _files.Busy = false;
        Assert.Null(_files.Actions.LooksFor);
    });

    // A copy to the card was cut, the PS2 came on again, and a Connect of Installed Games, which tells this tab nothing, looks for
    // it. The bar is there whichever place is shown, whether the tab is shown, was read before or after the look, or waits for Loadout Bay.
    [Theory]
    [InlineData("Memory card 1", "before")]
    [InlineData("USB stick in the PS2", "before")]
    [InlineData("USB stick in the PS2", "after")]
    [InlineData("USB stick in the PS2", "hidden")]
    [InlineData("USB stick in the PS2", "lost")]
    [InlineData("Memory card 1", "lost")]
    [InlineData("USB stick in the PS2", "beside")]
    public Task TheBarOfACutCopyIsThereAtTheFirstConnect(string place, string read) => RunAsync(async () =>
    {
        var card = _rig.Bay.Cards[0] = new FakeCard();
        var sent = PutRightRig.Made(700_000, 2);
        card.Put("a", sent[..300_000], _rig.Bay.PathClock);
        card.Put("a.part", sent, _rig.Bay.PathClock);
        var key = Context().Setup.Info.ConsoleKey!;
        _rig.Records.Open(
            new FilesRecord(0, key, FilesChange.Write, "mc0:/a", null, null, null, sent.Length, PutRightRig.Hash(sent), null, null, _rig.Clock.GetUtcNow(), PlaceMark.None),
            withoutCopy: true);
        if (read == "after")
        {
            await _putRights.LookAsync("ps2", key);
            await OpenedAsync();
        }
        else
        {
            await OpenedAsync();
        }

        _files.Open(_files.Places.Single(row => row.Name == place));
        await Until(() => _files.ShowsFolder);
        if (read == "hidden")
        {
            _files.Show(false);
        }

        if (read == "lost")
        {
            _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
            _files.Touched();
            await Until(() => _files.Pane.Card is not null);
            _connectFails = null;
        }

        if (read == "beside")
        {
            var look = _putRights.LookAsync("ps2", key);
            _files.ShowRead(Context());
            await look;
            await Until(() => _files.ShowsFolder);
        }
        else if (read != "after")
        {
            await _putRights.LookAsync("ps2", key);
        }

        _files.Show(true);
        Assert.Equal("mc0:/a", _files.Bar?.Find.Record.Ps2Path);
    });

    [Fact]
    public Task TheBarIsOfThePs2ShownAndOkClosesIt() => RunAsync(async () =>
    {
        // A new file on a memory card that was cut short: told once, and closed by reading it.
        var sent = PutRightRig.Made(7000, 2);
        var card = _rig.Bay.Cards[0] = new FakeCard();
        card.Put("a", sent[..3000], _rig.Bay.PathClock);
        card.Put("a.part", sent, _rig.Bay.PathClock);
        var key = Context().Setup.Info.ConsoleKey!;
        _rig.Records.Open(
            new FilesRecord(0, key, FilesChange.Write, "mc0:/a", null, null, null, sent.Length, PutRightRig.Hash(sent), null, null, _rig.Clock.GetUtcNow(), PlaceMark.None),
            withoutCopy: true);
        await OpenedAsync();
        Assert.Null(_files.Bar);
        await _putRights.LookAsync("ps2", key);
        var bar = _files.Bar!;
        Assert.Equal("mc0:/a", bar.Find.Record.Ps2Path);
        Assert.False(_files.Answer(bar.Find, FindAction.Leave));
        Assert.True(_files.Answer(bar.Find, FindAction.Ok));
        Assert.Null(_files.Bar);
    });
}
