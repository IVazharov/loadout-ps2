using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Files.PutRightRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// The Files tab's jobs from a press to what is read again after them (<see cref="FilesJobs"/>), on a window's thread as the App has them,
/// against a fake PS2 and a page that answers their questions.
/// </summary>
public sealed partial class FilesJobsTests : IDisposable
{
    private const string OplPartition = "hdd0:+OPL";

    private readonly PutRightRig _rig = new(new BayFreeSpace(1_953_525_168, 1_000_000_000));
    private readonly FakeClock _clock = new();
    private readonly FilesPutRights _putRights;
    private readonly FilesBrowser _files;
    private readonly Page _page;
    private readonly FilesJobs _jobs;
    private readonly List<CardNews> _said = [];
    private readonly List<Exception> _unexpected = [];
    private LoadoutBayException? _connectFails;
    private bool _expectsUnexpected;
    private bool _unexpectedFails;

    public FilesJobsTests()
    {
        _rig.Bay.Partitions = [new("+OPL", 1024), new("+MEDIA", 1024)];
        _rig.Bay.PlaceSpaces["hdd0:+MEDIA"] = new(1L << 30, 1L << 29, 8192, true, 0);
        _rig.Bay.PathFolders.Add("hdd0:+MEDIA");
        _rig.Set(Stick + "a.txt", Made(30, 1));
        _rig.Set(Stick + "b.txt", Made(10, 2));
        _rig.Set(Stick + "c.txt", Made(20, 3));
        _rig.Set(Stick + "APPS/BOOT.ELF", Made(40, 4));
        _rig.Set(Disk + "song.mp3", Made(50, 5));
        _rig.TheCard.WithFile("NOTE.TXT", Made(30, 6)).WithFile("OTHER.TXT", Made(31, 7));
        _putRights = new FilesPutRights(_rig.Rig.Turn, (_, ct) => _rig.Rig.ConnectAsync(ct), _rig.Rig.Records, _rig.Rig.Copies, _rig.Rig.Log);
        _files = new FilesBrowser(_rig.Rig.Turn, ConnectAsync, _rig.Rig.Copies, _putRights, _rig.Rig.Log, "0.12.0", clock: _clock);
        _files.FolderSaid += (_, news) => _said.Add(news);
        _files.ListSaid += (_, news) => _said.Add(news);
        _files.Unexpected += (_, ex) => _unexpected.Add(ex);
        _page = new Page(this);
        _jobs = new FilesJobs(
            _page, _files, _rig.Rig.Turn, ConnectAsync, _rig.Rig.Copies, _rig.Rig.Records, _putRights, files => _rig.Rig.Recycle(files), _ => true, _rig.Rig.Log,
            ex =>
            {
                _unexpected.Add(ex);
                if (_unexpectedFails)
                {
                    throw new IOException("The log.");
                }
            },
            _clock);
    }

    public void Dispose()
    {
        Assert.Equal(_expectsUnexpected ? 1 : 0, _unexpected.Count);
        Assert.Empty(_page.Wrong);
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

    private async Task<LoadoutBayClient> ConnectAsync(string host, CancellationToken cancellationToken)
    {
        var client = _connectFails is { } fails ? throw fails : await _rig.Rig.ConnectAsync(cancellationToken);
        _connected(client);
        return client;
    }

    private FilesContext Context(SetupSnapshot? setup = null) => new((setup ?? _rig.Setup) with { Stick = true, Card1 = true }, null, null);

    private string[] Names => [.. _files.Pane.Rows.Select(row => row.Name)];

    private int Listed(string path) => _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathBrowse && request.Path == path);

    private int RoomAsked(string root) => _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPlaceSpace && request.Path == root);

    private bool Quiet => _rig.Rig.Turn.Holder is null && _files.Places.Count > 0 && _files.Places.All(row => !row.Detail.Contains(FilesTexts.Reading, StringComparison.Ordinal));

    // The tab shown with a place open and every room read.
    private async Task OpenAsync(string place, FilesContext? context = null, string inner = "")
    {
        _files.Show(true);
        _files.ShowRead(context ?? Context());
        try
        {
            await Until(() => _files.ShowsFolder && Quiet);
        }
        catch (Xunit.Sdk.XunitException)
        {
            // What the tab says of it: under load the first connection of a run may fail.
            Assert.Fail("The tab didn't open: " + _files.Pane.Card + " / " + _rig.Rig.Turn.Holder + " / " + string.Join(" | ", _rig.Rig.Log.Recent));
        }

        _files.Open(_files.Places.Single(row => row.Name == place));
        await Until(() => _files.ShowsFolder);
        if (inner.Length > 0)
        {
            _files.Open(inner);
            await Until(() => _files.ShowsFolder);
        }
    }

    private Task OpenStickAsync() => OpenAsync("USB stick in the PS2");

    // The folder and the rooms were read again after a job: Loadout Bay's turn is free for a moment between two reads, so that is seen a few times.
    private async Task ReadAgainAsync()
    {
        for (var quiet = 0; quiet < 5; quiet++)
        {
            await Task.Delay(3);
            if (!(_files.ShowsFolder && Quiet))
            {
                await Until(() => _files.ShowsFolder && Quiet);
                quiet = 0;
            }
        }
    }

    private string PcFile(string name, int size = 10)
    {
        var path = Path.Combine(_rig.Rig.Beside("from"), name);
        File.WriteAllBytes(path, Made(size, 9));
        return path;
    }

    private void AnotherPs2() => _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);

    private void AnotherCard() => _rig.TheCard.Put("NOTE.TXT", Made(99, 8), _rig.Bay.PathClock);

    // Any of the jobs about the folder shown.
    private Task Press(FilesJobKind kind) => kind switch
    {
        FilesJobKind.CopyToPc => _jobs.CopyToPcAsync(_ => _rig.Rig.To),
        FilesJobKind.CopyToPs2 => _jobs.AddAsync(_ => [PcFile("new.txt")]),
        FilesJobKind.NewFolder => _jobs.NewFolderAsync(),
        FilesJobKind.Rename => _jobs.RenameAsync(),
        FilesJobKind.Delete => _jobs.DeleteAsync(),
        _ => _jobs.RestoreVersionAsync(),
    };

    private static byte[] Latin1(string text) => System.Text.Encoding.Latin1.GetBytes(text);

    private static FileAnswer Typed(string name) => new(0, 0, name);

    // ---- Each action ----

    [Fact]
    public Task ACopyToThisPcGoesToTheFolderPickedAndNothingIsReadAgain() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "APPS"]);
        var (listed, title) = (Listed(Stick), string.Empty);
        await _jobs.CopyToPcAsync(asked =>
        {
            title = asked;
            return _rig.Rig.To;
        });
        Assert.Equal("Choose where to copy 2 items on this PC", title);
        Assert.True(File.Exists(Path.Combine(_rig.Rig.To, "APPS", "BOOT.ELF")));
        var result = _page.Result!;
        Assert.Equal((CardNewsKind.Ok, "Copied 2 items to this PC", _rig.Rig.To), (result.News.Kind, result.News.Headline, result.ShowOnPc));
        Assert.Empty(_page.Asked);
        Assert.Equal(["a.txt", "APPS"], _files.Selected);

        // Only the job's own looks at the stick, at its start and after each file.
        Assert.True(_files.ShowsFolder);
        await Until(() => _rig.Rig.Turn.Holder is null);
        Assert.InRange(Listed(Stick) - listed, 1, 8);
        Assert.Equal((0, 0), (_page.SetupReads, _page.CardReads));
    });

    [Fact]
    public Task NoFolderPickedIsNoCopy() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var connections = _rig.Rig.Connections;
        await _jobs.CopyToPcAsync(_ => null);
        Assert.Equal((connections, 1), (_rig.Rig.Connections, _page.Ends));
        Assert.Null(_page.Result);
        Assert.Null(_jobs.Runs);
    });

    [Fact]
    public Task AFileThereAlreadyAsksAndTheAnswerDecides() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var there = Path.Combine(_rig.Rig.To, "a.txt");
        await File.WriteAllTextAsync(there, "old");
        _page.Answers = _ => null;
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal("Replace a.txt on this PC?", Assert.Single(_page.Asked).Title);
        Assert.Null(_page.Result);
        Assert.Equal("old", await File.ReadAllTextAsync(there));

        _page.Answers = _ => new FileAnswer((int)OnPcAlready.KeepBoth, 0, string.Empty);
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal("old", await File.ReadAllTextAsync(there));
        Assert.True(File.Exists(Path.Combine(_rig.Rig.To, "a (2).txt")));
    });

    [Fact]
    public Task WhatIsAddedIsSelectedAndTheRoomIsReadAgain() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var (rooms, others) = (RoomAsked(Stick), RoomAsked(OplPartition));
        await _jobs.AddAsync(into => into.Place == Place.Stick ? [PcFile("new.txt")] : null);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        await ReadAgainAsync();
        Assert.Contains("new.txt", Names);
        Assert.Equal(["new.txt"], _files.Selected);
        Assert.True(RoomAsked(Stick) > rooms + 1, "The stick's room wasn't read again.");
        Assert.Equal(others, RoomAsked(OplPartition));
    });

    [Fact]
    public Task AFileThatIsThereIsReplacedOnlyAfterAYes() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var was = _rig.Get(Stick + "a.txt");
        _page.Answers = _ => null;
        await _jobs.AddAsync(_ => [PcFile("a.txt", 77)]);
        Assert.Single(_page.Asked);
        Assert.Null(_page.Result);
        Assert.Equal(was, _rig.Get(Stick + "a.txt"));
        _page.Answers = _ => FileAnswer.Yes;
        await _jobs.AddAsync(_ => [PcFile("a.txt", 77)]);
        Assert.Equal(77, _rig.Get(Stick + "a.txt")!.Length);
        Assert.Equal(was, _rig.Get(Stick + "a.txt.bak"));
    });

    [Fact]
    public Task ANewFolderIsMadeAndSelected() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _page.Answers = question => Typed(question.Text!.Initial);
        await _jobs.NewFolderAsync();
        await ReadAgainAsync();
        Assert.Equal(["New folder"], _files.Selected);
        Assert.Equal("Made the folder New folder", _page.Result!.News.Headline);
        Assert.Contains("New folder", Names);
    });

    [Fact]
    public Task ARenamedFileStaysSelected() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ => Typed("z.txt");
        await _jobs.RenameAsync();
        await ReadAgainAsync();
        Assert.Equal(["APPS", "b.txt", "c.txt", "z.txt"], Names);
        Assert.Equal(["z.txt"], _files.Selected);
    });

    // The file asks first only since the question: that is asked once more, with the reason, and only its yes renames.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AReasonTheQuestionDidntTellIsAskedOnceMore(bool yes) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ =>
        {
            _rig.Bay.Verdicts = _ => new(BayPathClass.Confirm, "The PS2's start-up menu starts this file.");
            return _page.Asked.Count == 1 || yes ? Typed("z.txt") : null;
        };
        await _jobs.RenameAsync();
        Assert.Equal(2, _page.Asked.Count);
        Assert.Equal(CardQuestionKind.Warn, _page.Asked[1].Kind);
        Assert.Contains("The PS2's start-up menu starts this file.", _page.Asked[1].Body, StringComparison.Ordinal);
        Assert.Equal("z.txt", _page.Asked[1].Text!.Initial);
        Assert.Equal(yes, _rig.Get(Stick + "z.txt") is not null);
        Assert.Equal(yes ? "Renamed a.txt to z.txt" : null, _page.Result?.News.Headline);
    });

    // The row after is the list's as it is sorted: by size, largest last, b.txt (10), c.txt (20), a.txt (30).
    [Fact]
    public Task AfterADeleteTheNextRowOfTheListIsSelected() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.SortBy(FileColumn.Size);
        if (Names[1] != "b.txt")
        {
            _files.SortBy(FileColumn.Size);
        }

        Assert.Equal(["APPS", "b.txt", "c.txt", "a.txt"], Names);
        _files.Select(["c.txt"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        Assert.Equal(["APPS", "b.txt", "a.txt"], Names);
        Assert.Equal(["a.txt"], _files.Selected);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        Assert.Equal(["b.txt"], _files.Selected);
    });

    [Fact]
    public Task ANoToADeleteLeavesEverything() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ => null;
        await _jobs.DeleteAsync();
        Assert.Equal((1, 1), (_page.Asked.Count, _page.Ends));
        Assert.Null(_page.Result);
        Assert.NotNull(_rig.Get(Stick + "a.txt"));
        Assert.Equal(["a.txt"], _files.Selected);
    });

    [Fact]
    public Task WhatADeleteTookIsPutBack() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var was = _rig.Get(Stick + "a.txt");
        _files.Select(["a.txt"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        var deleted = _page.Result!;
        Assert.Null(_rig.Get(Stick + "a.txt"));
        Assert.True(File.Exists(deleted.ShowOnPc));
        Assert.Equal("Put it back", FilesTexts.PutBackLinkOf(deleted.Restore!));

        await _jobs.PutBackAsync(deleted);
        await ReadAgainAsync();
        Assert.Equal(was, _rig.Get(Stick + "a.txt"));
        Assert.Equal((CardNewsKind.Ok, true), (_page.Result!.News.Kind, _page.Result.Sent));
        Assert.Null(_page.Result.Restore);
        Assert.Equal(["a.txt"], _files.Selected);
    });

    // The link stays beside the news of one that didn't bring it back.
    [Fact]
    public Task AFailedPutItBackCanBePressedAgain() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        var deleted = _page.Result!;
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await _jobs.PutBackAsync(deleted);
        Assert.Equal(("Nothing was restored", deleted.Restore, deleted.ShowOnPc), (_page.Result!.News.Headline, _page.Result.Restore, _page.Result.ShowOnPc));
        _connectFails = null;
        await _jobs.PutBackAsync(_page.Result);
        Assert.NotNull(_rig.Get(Stick + "a.txt"));
    });

    [Fact]
    public Task AnEarlierVersionIsRestored() => RunAsync(async () =>
    {
        var old = Made(25, 11);
        _rig.Set(Stick + "a.txt.bak", old);
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.RestoreVersionAsync();
        Assert.Equal("Restore an earlier version of a.txt?", Assert.Single(_page.Asked).Title);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(old, _rig.Get(Stick + "a.txt"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ARestoreAlsoAsksAReasonOnceMore(bool yes) => RunAsync(async () =>
    {
        var (old, now) = (Made(25, 11), _rig.Get(Stick + "a.txt"));
        _rig.Set(Stick + "a.txt.bak", old);
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ =>
        {
            _rig.Bay.Verdicts = _ => new(BayPathClass.Confirm, "The PS2's start-up menu starts this file.");
            return _page.Asked.Count == 1 || yes ? FileAnswer.Yes : null;
        };
        await _jobs.RestoreVersionAsync();
        Assert.Equal(2, _page.Asked.Count);
        Assert.Equal(yes ? old : now, _rig.Get(Stick + "a.txt"));
    });

    [Fact]
    public Task AFileWithoutAnEarlierVersionSaysSo() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.RestoreVersionAsync();
        Assert.Equal(("Nothing was restored", FilesTexts.NoEarlierVersion), (_page.Result!.News.Headline, _page.Result.News.Detail));
    });

    // A damaged folder lists one name twice: the delete says so, and changes nothing.
    [Fact]
    public Task ANameListedTwiceIsAnAnswerInWords() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var folder = _files.JobBegins()!.Folder!;
        _files.JobEnded([]);
        var twice = folder with { Browse = folder.Browse with { Entries = [.. folder.Browse.Entries, folder.Browse.Entries.First(entry => entry.Name == "a.txt")] } };
        var plan = await _rig.Runner.PlanDeleteAsync(twice, ["a.txt", "b.txt"], Context(), new Progress<CardNews>(), CancellationToken.None);
        Assert.StartsWith("This folder lists a.txt more than once.", plan.Off, StringComparison.Ordinal);
        Assert.EndsWith("Tools, Check.", plan.Off, StringComparison.Ordinal);
        Assert.Null(plan.Question);
        var copy = await _rig.Runner.PlanCopyToPcAsync(twice, ["a.txt"], _rig.Rig.To, new Progress<CardNews>(), CancellationToken.None);
        Assert.Equal((1, "a.txt"), (copy.Files, Assert.Single(copy.Names)));
        Assert.Null(copy.Refusal);
    });

    // ---- Which PS2, stick and card ----

    [Theory]
    [InlineData(FilesJobKind.CopyToPc, "Nothing was copied")]
    [InlineData(FilesJobKind.CopyToPs2, "Nothing was copied")]
    [InlineData(FilesJobKind.NewFolder, "No folder was made")]
    [InlineData(FilesJobKind.Rename, "Nothing was renamed")]
    [InlineData(FilesJobKind.Delete, "Nothing was deleted")]
    [InlineData(FilesJobKind.RestoreVersion, "Nothing was restored")]
    public Task AnotherPs2IsNeverAskedAboutNorChanged(FilesJobKind kind, string nothing) => RunAsync(async () =>
    {
        _rig.Set(Stick + "a.txt.bak", Made(25, 11));
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var before = _rig.All(Stick);
        AnotherPs2();
        await Press(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), _page.Result!.News.Headline);
        Assert.StartsWith(nothing, _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(before, _rig.All(Stick));
        Assert.Empty(Directory.GetFiles(_rig.Rig.To));

        // The folder is read again, which shows that it is of another PS2.
        await Until(() => _files.Pane.Card is not null);
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), _files.Pane.Card!.Headline);
    });

    // A tab whose read has no key is of an address alone: a PS2 that gives one there by now may be any. And the other way round.
    [Theory]
    [InlineData(true, FilesJobKind.CopyToPs2)]
    [InlineData(true, FilesJobKind.Delete)]
    [InlineData(false, FilesJobKind.Rename)]
    [InlineData(false, FilesJobKind.Delete)]
    public Task APs2ThatCantBeToldFromAnotherIsNotChanged(bool readWithout, FilesJobKind kind) => RunAsync(async () =>
    {
        const string Key = "0123456789ABCDEF";
        await OpenAsync("USB stick in the PS2", readWithout ? Context(_rig.Setup with { Info = _rig.Setup.Info with { ConsoleKey = null } }) : null);
        _files.Select(["a.txt"]);
        var before = _rig.All(Stick);
        if (!readWithout)
        {
            _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace(Key, string.Empty, StringComparison.Ordinal);
        }

        await Press(kind);

        Assert.Empty(_page.Asked);
        Assert.Equal("This may be another PS2", _page.Result!.News.Headline);
        Assert.Contains("Loadout can't tell whether the PS2 at " + _rig.Setup.Host + " is the one whose files it shows", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(before, _rig.All(Stick));
    });

    // It took the place of the one asked about while the question stood.
    [Theory]
    [InlineData(FilesJobKind.CopyToPc)]
    [InlineData(FilesJobKind.CopyToPs2)]
    [InlineData(FilesJobKind.NewFolder)]
    [InlineData(FilesJobKind.Rename)]
    [InlineData(FilesJobKind.Delete)]
    [InlineData(FilesJobKind.RestoreVersion)]
    public Task AnotherPs2AfterTheQuestionIsLeftAlone(FilesJobKind kind) => RunAsync(async () =>
    {
        _rig.Set(Stick + "a.txt.bak", Made(25, 11));
        _rig.Set(Stick + "new.txt", Made(25, 12));
        await File.WriteAllTextAsync(Path.Combine(_rig.Rig.To, "a.txt"), "old");
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var before = _rig.All(Stick);
        _page.Answers = _ =>
        {
            AnotherPs2();
            return Typed("z.txt");
        };
        await Press(kind);
        Assert.Single(_page.Asked);
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), _page.Result!.News.Headline);
        Assert.Equal(before, _rig.All(Stick));
        Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(_rig.Rig.To, "a.txt")));
    });

    [Theory]
    [InlineData(FilesJobKind.CopyToPc)]
    [InlineData(FilesJobKind.CopyToPs2)]
    [InlineData(FilesJobKind.NewFolder)]
    [InlineData(FilesJobKind.Rename)]
    [InlineData(FilesJobKind.Delete)]
    [InlineData(FilesJobKind.RestoreVersion)]
    public Task AnotherStickIsSaidBeforeAnyQuestion(FilesJobKind kind) => RunAsync(async () =>
    {
        _rig.Set(Stick + "a.txt.bak", Made(25, 11));
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var (before, listed) = (_rig.All(Stick), Listed(Stick));
        _rig.Rig.PutIn(CopyRig.AnotherStick);
        await Press(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.Equal(before, _rig.All(Stick));
        await ReadAgainAsync();
        Assert.True(Listed(Stick) >= listed + 2, "The folder wasn't read again.");
    });

    // A card has no mark: what is selected on it must be what was listed.
    [Theory]
    [InlineData(FilesJobKind.CopyToPc)]
    [InlineData(FilesJobKind.Rename)]
    [InlineData(FilesJobKind.Delete)]
    public Task AnotherCardIsSaidBeforeAnyQuestion(FilesJobKind kind) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        AnotherCard();
        await Press(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal("Memory card 1 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.Equal(99, _rig.TheCard.File("NOTE.TXT")!.Length);
    });

    [Theory]
    [InlineData(FilesJobKind.Rename, "Nothing was renamed")]
    [InlineData(FilesJobKind.Delete, "Nothing was deleted")]
    [InlineData(FilesJobKind.CopyToPc, "Nothing was copied")]
    public Task WithoutLoadoutBayNothingIsAskedAndTheFolderIsReadAgain(FilesJobKind kind, string headline) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await Press(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Error, headline), (_page.Result!.News.Kind, _page.Result.News.Headline));
        await Until(() => _files.Pane.Card is not null);
    });

    // ---- While a job runs ----

    [Fact]
    public Task NoPlaceOrFolderOpensMeanwhile() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        var job = _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal(FilesJobKind.CopyToPc, _jobs.Runs);
        var listed = _rig.Bay.PathRequests.Count(request => request.Path == Disk.TrimEnd('/'));
        _files.Open(_files.Places.Single(row => row.Name == "+OPL"));
        _files.Open("APPS");
        _files.Touched();
        Assert.Equal(CardTexts.WaitForPage, _files.Footer);
        Assert.Equal(["APPS", "a.txt", "b.txt", "c.txt"], Names);

        var rooms = RoomAsked(OplPartition);

        // No second job, whatever is pressed.
        await _jobs.DeleteAsync();
        Assert.Equal((0, 1), (_page.Ends, _page.Begins));
        goes.Set();
        await job;
        Assert.Equal(listed, _rig.Bay.PathRequests.Count(request => request.Path == Disk.TrimEnd('/')));

        // What another page's work touched meanwhile is read now, OPL's partition too, which the job had nothing to do with.
        await Until(() => RoomAsked(OplPartition) > rooms && _files.ShowsFolder && Quiet);
        _files.Open("APPS");
        await Until(() => _files.ShowsFolder && Names is ["BOOT.ELF"]);
    });

    [Fact]
    public Task CancelSaysThatItStopsUntilTheStepIsDone() => RunAsync(async () =>
    {
        _rig.Set(Stick + "a.txt", Made(200_000, 1));
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt"]);
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        var job = _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        await Until(() => _page.Lines.Exists(line => line.News.Headline == "Copying 2 items to this PC"));
        Assert.True(_page.Lines[^1].CanStop);
        _page.Stop!.Cancel();
        Assert.StartsWith("Stopping.", _page.Lines[^1].News.Detail, StringComparison.Ordinal);
        Assert.False(_page.Lines[^1].CanStop);
        goes.Set();
        await job;
        Assert.Equal((CardNewsKind.Warn, "Copy stopped"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.All(_page.Lines, line => Assert.True(line.News.RailLine is "Looking at files" or "Copying 1 of 2" or "Copying 1 of 2 \u00B7 0%", line.News.RailLine));
    });

    [Fact]
    public Task AJobThatSaysNothingSaysThatItRuns() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo)
            {
                goes.Wait(Limit);
            }
        };
        _page.Answers = _ => null;
        var job = _jobs.RenameAsync();
        await Task.Delay(30);
        Assert.Empty(_page.Lines);
        _clock.Advance(FilesBrowser.SaidAfter);
        await Until(() => _page.Lines.Count > 0);
        var (line, canStop) = _page.Lines[0];
        Assert.Equal(("Looking at the PS2's files", "Loadout Bay at " + _rig.Setup.Host + ".", "Looking at files", true), (line.Headline, line.Detail, line.RailLine, canStop));
        goes.Set();
        await job;

        // None comes late, over the question's or the page's own status.
        var lines = _page.Lines.Count;
        _clock.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(30);
        Assert.Equal(lines, _page.Lines.Count);
    });

    // Pressed while the PS2 is still looked at, before a question: nothing was asked, so there is nothing to tell.
    [Fact]
    public Task ACancelBeforeTheQuestionAsksNothing() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo)
            {
                _page.Stop!.Cancel();
            }
        };
        await _jobs.RenameAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal(1, _page.Ends);
        Assert.Null(_page.Result);
    });

    // Its wait for a first line is over with it, also where the question got a no.
    [Fact]
    public Task NoLineComesAfterTheEnd() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ => null;
        await _jobs.RenameAsync();
        Assert.Equal((1, 0), (_page.Ends, _page.Lines.Count));
        _clock.Advance(FilesBrowser.SaidAfter);
        await Task.Delay(30);
        Assert.Empty(_page.Lines);
    });

    // Stopped before anything was deleted: nothing the other tabs read is old.
    [Fact]
    public Task ADeleteStoppedInItsCopyReadsNothingAgain() => RunAsync(async () =>
    {
        _rig.Set(Disk + "VMC/card.bin", Made(20, 1));
        await OpenAsync("+OPL", inner: "VMC");
        _files.Select(["card.bin"]);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _page.Stop!.Cancel();
            }
        };
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Warn, 0), (_page.Result!.News.Kind, _page.CardReads));
        Assert.NotNull(_rig.Get(Disk + "VMC/card.bin"));
        Assert.Equal(["card.bin"], _files.Selected);
    });

    [Fact]
    public Task AStepNoCancelStopsShowsNone() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ => Typed("z.txt");
        await _jobs.RenameAsync();
        Assert.Contains(_page.Lines, line => line.News.Headline == "Renaming a.txt to z.txt" && !line.CanStop);
    });

    [Fact]
    public Task ClosingWaitsForTheJobsEnd() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        Assert.Null(_jobs.Closing);
        Assert.True(_jobs.StopAsync().IsCompleted);
        using var goes = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                goes.Wait(Limit);
            }
        };
        var job = _jobs.DeleteAsync();
        await Until(() => _page.Asked.Count == 1 && _page.Lines.Exists(line => line.News.Headline == FilesTexts.CopyingBeforeDelete));
        Assert.Contains("deleting files", _jobs.Closing, StringComparison.Ordinal);
        Assert.Equal(new ClosingWords("Stop deleting and close Loadout?", "Nothing is deleted yet. Loadout copies the files to this PC first."), _jobs.ClosingAlone);
        Assert.Null(_jobs.ClosingWaits);
        Assert.Equal("Stops it. What is deleted by then stays deleted.", _jobs.CancelTip);
        Assert.Equal(0, _page.Ends);
        var stops = _jobs.StopAsync();
        goes.Set();
        await stops;
        Assert.Equal(1, _page.Ends);
        await job;
        Assert.NotNull(_rig.Get(Stick + "a.txt"));
    });

    [Fact]
    public Task AnErrorNobodyExpectedEndsTheJobAndTheNextOneRuns() => RunAsync(async () =>
    {
        _expectsUnexpected = true;
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.CopyToPcAsync(_ => throw new InvalidOperationException("No."));
        Assert.Equal((FilesTexts.JobStopped, 1), (_page.Result!.News, _page.Ends));
        await ReadAgainAsync();
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    [Fact]
    public Task WhileThePageRunsSomethingElseNothingBegins() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.IsBusy = true;
        await _jobs.DeleteAsync();
        Assert.Equal((0, 0, null), (_page.Ends, _page.Asked.Count, _jobs.Runs));
        _page.IsBusy = false;
        await _jobs.DeleteAsync();
        Assert.Equal(1, _page.Ends);
    });

    // A file that can't be read is asked about by name before it goes without a copy, and a no leaves it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ADamagedFileIsDeletedOnlyAfterItsOwnQuestion(bool yes) => RunAsync(async () =>
    {
        await OpenAsync("+OPL");
        _files.Select(["song.mp3"]);
        _rig.Bay.PathReadStatus = path => path == Disk + "song.mp3" ? BayWire.StatusIo : 0;
        _page.Answers = _ => yes || _page.Asked.Count == 1 ? FileAnswer.Yes : null;
        await _jobs.DeleteAsync();
        Assert.Equal(["Delete song.mp3 from the PS2?", "Delete song.mp3 for good?"], _page.Asked.Select(question => question.Title));
        Assert.Equal((CardQuestionKind.Warn, true, true), (_page.Asked[1].Kind, _page.Asked[1].CancelIsDefault, _page.Asked[1].Destructive));
        Assert.Equal(yes, _rig.Get(Disk + "song.mp3") is null);
        Assert.Equal(yes ? (CardNewsKind.Ok, "Deleted song.mp3 from +OPL") : (CardNewsKind.Error, "Nothing was deleted"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.Equal(1, _page.Ends);
    });

    // The second connection of a copy, after an error of the disk's, met another PS2: what came by then is still said to be here.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ACopyThatMeetsAnotherPs2SaysWhatItHas(bool some) => RunAsync(async () =>
    {
        _rig.Set(Disk + "track.mp3", Made(60, 6));
        await OpenAsync("+OPL");
        _files.Select(["song.mp3", "track.mp3"]);
        _rig.Bay.PathReadStatus = path =>
        {
            if (path != Disk + (some ? "track.mp3" : "song.mp3"))
            {
                return 0;
            }

            AnotherPs2();
            return BayWire.StatusIo;
        };
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        var news = _page.Result!.News;
        Assert.Equal(some ? "The copy stopped: the connection to Loadout Bay was lost" : "Another PS2 answers at " + Context().Setup.Host + " now", news.Headline);
        Assert.Equal(some, news.Detail.Contains("1 of 2 files", StringComparison.Ordinal));
        Assert.Equal(!some, news.Detail.Contains("Nothing was copied", StringComparison.Ordinal));
    });

    // ---- What is read again ----

    [Theory]
    [InlineData("+OPL", "VMC", 1)]
    [InlineData("+OPL", "ART", 0)]
    [InlineData("+MEDIA", "VMC", 0)]
    public Task OplsMemoryCardsAreReadAgain(string place, string folder, int times) => RunAsync(async () =>
    {
        _rig.Set("hdd0:" + place + "/" + folder + "/card.bin", Made(20, 1));
        await OpenAsync(place, inner: folder);
        _files.Select(["card.bin"]);
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Ok, times, 0), (_page.Result!.News.Kind, _page.CardReads, _page.SetupReads));
    });

    [Fact]
    public Task AMemoryCardIsReadAgainAfterAChangeOfIt() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal(0, _page.CardReads);
        await _jobs.DeleteAsync();
        Assert.Equal((1, 0), (_page.CardReads, _page.SetupReads));
    });

    // The tabs that read the file hear of it, by one read that has the memory cards too, and the folder comes back with the next row.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AfterAChangeToOplsSettingsThePageReadsAgain(bool reads) => RunAsync(async () =>
    {
        _rig.Set(Disk + "conf_opl.cfg", Made(20, 1));
        var setup = Snapshot(_rig.Bay.ConsoleInfo, FileOf(Disk + "conf_opl.cfg", "x=1"));
        await OpenAsync("+OPL", Context(setup));
        _files.Select(["conf_opl.cfg"]);
        _page.SetupRead = () =>
        {
            if (reads)
            {
                _files.ShowRead(Context());
            }

            return reads;
        };
        await _jobs.DeleteAsync();
        Assert.Equal((1, 0), (_page.SetupReads, _page.CardReads));
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        await Until(() => _files.ShowsFolder && Quiet && !Names.Contains("conf_opl.cfg"));
        Assert.Equal(["song.mp3"], _files.Selected);
    });

    // Another PS2 answered, so nothing was changed: PS2 Setup isn't read for it, whose news would then speak of a page that is empty by now, and the page
    // in place of the folder says what the news say.
    [Fact]
    public Task TheNewsAndTheEmptyPageSayTheSameOfAnotherPs2() => RunAsync(async () =>
    {
        _rig.Set(Disk + "conf_opl.cfg", Made(20, 1));
        await OpenAsync("+OPL", Context(Snapshot(_rig.Bay.ConsoleInfo, FileOf(Disk + "conf_opl.cfg", "x=1"))));
        _files.Select(["conf_opl.cfg"]);
        _page.SetupRead = () => false;
        AnotherPs2();
        await _jobs.DeleteAsync();
        await Until(() => _files.Pane.Card is not null);
        var news = _page.Result!.News;
        Assert.Equal((Ps2Texts.AnswersAt(_rig.Setup.Host), "Nothing was deleted. Connect again to see its files."), (news.Headline, news.Detail));
        Assert.Equal((news.Headline, news.Detail), (_files.Pane.Card!.Headline, _files.Pane.Card.Detail));
        Assert.Equal((0, 0), (_page.SetupReads, _page.AppReads));

        // Without such a job the page says it in its own words.
        _files.Open(_files.Places[0]);
        await Until(() => _files.Pane.Card is not null && Quiet);
        Assert.Equal(news.Headline, _files.Pane.Card!.Headline);
    });

    [Fact]
    public Task AJobEndsOnlyOnceThePageHasReadAgain() => RunAsync(async () =>
    {
        _rig.Set(Disk + "conf_opl.cfg", Made(20, 1));
        await OpenAsync("+OPL", Context(Snapshot(_rig.Bay.ConsoleInfo, FileOf(Disk + "conf_opl.cfg", "x=1"))));
        _files.Select(["conf_opl.cfg"]);
        _page.SetupRead = () =>
        {
            Assert.Equal((0, FilesJobKind.Delete), (_page.Ends, _jobs.Runs));
            return false;
        };
        await _jobs.DeleteAsync();
        Assert.Equal((1, 1), (_page.SetupReads, _page.Ends));
    });

    // Its own news, that the folder isn't there any more, never take the place of the job's.
    [Fact]
    public Task TheFoldersNewsStayOutAfterAJob() => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", inner: "APPS");
        _files.Select(["BOOT.ELF"]);
        _page.Answers = _ =>
        {
            _rig.Remove(Stick + "APPS/BOOT.ELF");
            _rig.Bay.PathFolders.Remove("mass0:/APPS");
            return FileAnswer.Yes;
        };
        await _jobs.DeleteAsync();
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
        await ReadAgainAsync();
        Assert.Contains("a.txt", Names);
        Assert.Empty(_said);
    });

    // ---- The last way to start Loadout Bay ----

    private const string InApps = "APPS/Loadout-Bay/loadout-bay.elf";
    private const string Started = "mine/BAY.ELF";

    // A menu that starts both: Loadout Bay's app in OPL's APPS, by the page's read, and the file it was started from, which it names from memory.
    private async Task<FilesContext> TwoWaysAsync(string inner = "")
    {
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(Disk + Started, Made(3000, 3));
        _rig.Set(Disk + "mine/notes.txt", Made(30, 4));
        _rig.Set(FreeHdBootCnf, Latin1(MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps, "Another|hdd0:+OPL:pfs:/" + Started)));
        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=hdd0:+OPL/" + Started + "\nconsole_id=0123456789ABCDEF\n";
        var setup = Snapshot(
            _rig.Bay.ConsoleInfo,
            FileOf(FreeHdBootCnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps, "Another|hdd0:+OPL:pfs:/" + Started))) with { Apps = [BayInApps()] };
        var context = Context(setup);
        await OpenAsync("+OPL", context, inner);
        return context;
    }

    private async Task UpAsync()
    {
        await ReadAgainAsync();
        _files.Up();
        await ReadAgainAsync();
    }

    // The delete of APPS, or of the other way, says why it keeps it, before any question.
    private async Task KeptAsync(string name, string path)
    {
        var asked = _page.Asked.Count;
        _files.Select([name]);
        await _jobs.DeleteAsync();
        Assert.Equal(("Nothing was deleted", FilesTexts.LastWay, asked), (_page.Result!.News.Headline, _page.Result.News.Detail, _page.Asked.Count));
        Assert.NotNull(_rig.Get(path));
    }

    [Fact]
    public Task WithBothWaysThereEitherMayGo() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _files.Select(["APPS"]);
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // a. The file Loadout Bay was started from went, and Loadout was restarted since, or another PC deletes: Loadout Bay names it all the same.
    [Fact]
    public Task AWayThatWentBeforeLoadoutStartedDoesntCount() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _rig.Remove(Disk + Started);
        await KeptAsync("APPS", Disk + InApps);
    });

    // b. Its folder was deleted in part: the folder is still there, the file isn't.
    [Fact]
    public Task AWayInAFolderDeletedInPartDoesntCount() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        for (var i = 0; i < 6; i++)
        {
            _rig.Set(Disk + "mine/z" + i, Made(10, i));
        }

        _rig.Bay.DeletePlacesAReply = 1;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete && _rig.Get(Disk + Started) is null)
            {
                _page.Stop!.Cancel();
            }
        };
        _files.Select(["mine"]);
        await _jobs.DeleteAsync();
        _rig.Bay.BeforePathRequest = null;
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Null(_rig.Get(Disk + Started));
        await ReadAgainAsync();
        Assert.Contains("mine", Names);
        await KeptAsync("APPS", Disk + InApps);
    });

    // c. The page couldn't read again after the first went, so its read still has the app.
    [Fact]
    public Task AWayThePagesOldReadHasDoesntCount() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _page.SetupRead = () => false;
        _files.Select(["APPS"]);
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Ok, 1, 1), (_page.Result!.News.Kind, _page.SetupReads, _page.AppReads));
        await ReadAgainAsync();
        _files.Open("mine");
        await ReadAgainAsync();
        await KeptAsync("BAY.ELF", Disk + Started);

        // Nor does it get another name.
        _page.Answers = _ => Typed("OLD.ELF");
        await _jobs.RenameAsync();
        Assert.Equal(("BAY.ELF keeps its name", FilesTexts.LastWay), (_page.Result!.News.Headline, _page.Result.News.Detail));
        Assert.NotNull(_rig.Get(Disk + Started));
    });

    // Its stick or card is out, so nothing starts from it.
    [Theory]
    [InlineData(BayWire.StatusNoDevice)]
    [InlineData(BayWire.StatusBadOplPartition)]
    public Task AWayOnAPlaceThatIsOutDoesntCount(int status) => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _rig.Bay.PathTreeStatus = path => path == Disk + Started ? status : 0;
        await KeptAsync("APPS", Disk + InApps);
    });

    // A file that can't be looked at stops only what it matters to, and is named there.
    [Fact]
    public Task AWayThatCantBeLookedAtStopsNothingElse() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _rig.Bay.PathTreeStatus = path => path == Disk + Started ? BayWire.StatusIo : 0;
        _files.Select(["song.mp3"]);
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        await ReadAgainAsync();
        _files.Select(["APPS"]);
        await _jobs.DeleteAsync();
        Assert.Equal("Nothing was deleted", _page.Result!.News.Headline);
        Assert.StartsWith("Loadout couldn't check BAY.ELF, which starts Loadout Bay: ", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(_rig.Get(Disk + InApps));
    });

    // Two menus start it, and the page's read is from before one of them went, was changed, or can't be read any more.
    [Theory]
    [InlineData("there", true)]
    [InlineData("gone", false)]
    [InlineData("changed", false)]
    [InlineData("unread", false)]
    public Task AMenuThePagesOldReadHasDoesntCount(string other, bool goes) => RunAsync(async () =>
    {
        const string OnStick = "mass0:/FREEHDB.CNF";
        var menu = MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps);
        var info = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + OnStick) + "console_id=0123456789ABCDEF\n";
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(OnStick, Latin1(menu));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.Bay.ConsoleInfo = info;
        await OpenAsync("USB stick in the PS2", Context(Snapshot(info, FileOf(FreeHdBootCnf, menu), FileOf(OnStick, menu)) with { Apps = [BayInApps()] }));
        if (other == "gone")
        {
            _rig.Remove(FreeHdBootCnf);
        }
        else if (other == "changed")
        {
            _rig.Set(FreeHdBootCnf, Latin1(MenuText("Mine|mass:/BOOT/MINE.ELF")));
        }
        else if (other == "unread")
        {
            _rig.Bay.PathReadStatus = path => path == FreeHdBootCnf ? BayWire.StatusIo : 0;
        }

        _files.Select(["FREEHDB.CNF"]);
        await _jobs.DeleteAsync();
        Assert.Equal(goes, _page.Result!.News.Kind == CardNewsKind.Ok);
        Assert.Equal(goes, _rig.Get(OnStick) is null);
        Assert.Equal(goes ? 1 : 0, _page.Asked.Count);

        // One that only can't be read now isn't gone: it may be deleted itself next.
        Assert.Equal(other == "unread", _page.Result.News.Detail.StartsWith("Loadout couldn't check FREEHDB.CNF, which starts Loadout Bay: ", StringComparison.Ordinal));
    });

    // A launcher new since the page's read, which CONSOLE_INFO names now, is a way too.
    [Fact]
    public Task ALauncherNewSinceThePagesReadCounts() => RunAsync(async () =>
    {
        const string OnStick = "mass0:/FREEHDB.CNF";
        var menu = MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps);
        const string Key = "console_id=0123456789ABCDEF\n";
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(OnStick, Latin1(menu));
        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + OnStick) + Key;
        await OpenAsync("USB stick in the PS2", Context(Snapshot(_rig.Bay.ConsoleInfo, FileOf(OnStick, menu)) with { Apps = [BayInApps()] }));
        _files.Select(["FREEHDB.CNF"]);
        await _jobs.DeleteAsync();
        Assert.Equal((FilesTexts.LastWay, 0), (_page.Result!.News.Detail, _page.Asked.Count));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + OnStick) + Key;
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Null(_rig.Get(OnStick));
    });

    // PS2BBL starts FreeMcBoot out of OPL's APPS, and its menu Loadout Bay: without that program it isn't a way.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ALauncherThatAnotherStartsFromAppsIsAskedForToo(bool there) => RunAsync(async () =>
    {
        const string Buttons = "mc0:/SYS-CONF/PS2BBL.INI";
        const string OnCard = "mc0:/SYS-CONF/FREEMCB.CNF";
        const string Program = "APPS/FMCBD-1.966/FMCBD-1.966.ELF";
        const string Proof = "hdd0:__common:pfs:/BOOT/BOOT.ELF";
        var ini = "LK_AUTO_E1 = hdd0:+OPL:pfs:/" + Program + "\r\nLK_R3_E1 = " + Proof + "\r\n";
        var chained = MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps, "Other|" + Proof);
        var menu = MenuText("Another|hdd0:+OPL:pfs:/" + Started);
        var info = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "ps2bbl|" + Buttons, "fmcb|" + OnCard) + "bay=hdd0:+OPL/" + Started + "\nconsole_id=0123456789ABCDEF\n";
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(Disk + Program, Made(4000, 2));
        _rig.Set(Disk + Started, Made(3000, 3));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.TheCard.WithFolder("SYS-CONF").WithFile("SYS-CONF/PS2BBL.INI", Latin1(ini)).WithFile("SYS-CONF/FREEMCB.CNF", Latin1(chained));
        _rig.Bay.ConsoleInfo = info;
        var read = Snapshot(info, FileOf(FreeHdBootCnf, menu), FileOf(Buttons, ini), FileOf(OnCard, chained)) with
        {
            Apps = [BayInApps(), AppInApps("FMCBD-1.966", "FreeMcBoot", "FMCBD-1.966.ELF")],
        };
        await OpenAsync("+OPL", Context(read), "mine");
        if (!there)
        {
            _rig.Remove(Disk + Program);
        }

        _files.Select(["BAY.ELF"]);
        await _jobs.DeleteAsync();
        Assert.Equal((there, there), (_page.Result!.News.Kind == CardNewsKind.Ok, _rig.Get(Disk + Started) is null));
    });

    // A card or stick that only gives errors has no way anybody could be sure of, and is no reason to refuse what isn't on it.
    [Theory]
    [InlineData("mc1:/", false)]
    [InlineData("mc1:/", true)]
    [InlineData("mass0:/", false)]
    [InlineData("mass0:/", true)]
    public Task ACardOrStickThatCantBeReadStopsNothingElse(string root, bool pageReadIt) => RunAsync(async () =>
    {
        var settings = root + (root == "mc1:/" ? "OPL/conf_opl.cfg" : "conf_opl.cfg");
        await TwoWaysAsync();
        if (pageReadIt)
        {
            _files.ShowRead(Context(Snapshot(
                _rig.Bay.ConsoleInfo, FileOf(settings, "hdd_mode=1\r\n"),
                FileOf(FreeHdBootCnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/" + InApps, "Another|hdd0:+OPL:pfs:/" + Started))) with { Apps = [BayInApps()] }));
            await Until(() => _files.ShowsFolder && Quiet);
        }

        _rig.Bay.PathListStatus = path => path.StartsWith(root[..^1], StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        _rig.Bay.PathReadStatus = path => path == settings ? BayWire.StatusIo : 0;
        _files.Select(["APPS"]);
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        await ReadAgainAsync();
        await KeptAsync("mine", Disk + Started);
    });

    // The one menu that starts Loadout Bay gives an error just now, on a card or stick the page read it from: it may read again a moment later.
    [Theory]
    [InlineData("mc0:/SYS-CONF/FREEMCB.CNF", true)]
    [InlineData("mc0:/SYS-CONF/FREEMCB.CNF", false)]
    [InlineData("mass0:/FREEMCB.CNF", true)]
    [InlineData("mass0:/FREEMCB.CNF", false)]
    public Task AMenuThatGivesAnErrorJustNowMayStillBeTheLastWay(string path, bool reads) => RunAsync(async () =>
    {
        await OneMenuAsync(path, "APPS");
        _rig.Bay.PathReadStatus = asked => asked == path && !reads ? BayWire.StatusIo : 0;
        await KeptAsync("Loadout-Bay", Disk + InApps);
    });

    // Where the change is on that stick too, a menu on it that can't be looked at stops it and is named.
    [Fact]
    public Task AMenuOnTheStickOfTheChangeIsNamed() => RunAsync(async () =>
    {
        const string Menu = "mass0:/FREEMCB.CNF";
        const string OnStick = "mass0:/BAY/loadout-bay.elf";
        _rig.Set(OnStick, Made(3000, 4));
        await OneMenuAsync(Menu, string.Empty, "Mine|mass:/BAY/loadout-bay.elf");
        _rig.Bay.PathReadStatus = asked => asked == Menu ? BayWire.StatusIo : 0;
        _files.Select(["BAY"]);
        await _jobs.DeleteAsync();
        Assert.Equal("Nothing was deleted", _page.Result!.News.Headline);
        Assert.StartsWith("Loadout couldn't check FREEMCB.CNF, which starts Loadout Bay: ", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(_rig.Get(OnStick));
    });

    // An install that began, or a lost connection, is no word of a file on the stick: it isn't taken for gone, nor for one that can't be read.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnAnswerThatIsntOfTheFileEndsTheChange(bool runningFile) => RunAsync(async () =>
    {
        const string Running = "mass0:/BAY/BAY.ELF";
        const string Settings = "mass0:/conf_opl.cfg";
        await TwoWaysAsync();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("bay=hdd0:+OPL/" + Started, "bay=" + (runningFile ? Running : "hdd0:+OPL/" + Started), StringComparison.Ordinal);
        _rig.Bay.PathTreeStatus = asked => asked == Running ? BayWire.StatusBusy : 0;
        _rig.Bay.PathReadStatus = asked => asked == Settings && !runningFile ? BayWire.StatusBusy : 0;
        _files.Select(["APPS"]);
        await _jobs.DeleteAsync();
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.NotEqual(FilesTexts.LastWay, _page.Result.News.Detail);
        Assert.NotNull(_rig.Get(Disk + InApps));
    });

    // Loadout Bay's app, which one menu alone starts, as the page read both.
    private async Task OneMenuAsync(string path, string inner, params string[] more)
    {
        var menu = MenuText(["Loadout Bay|hdd0:+OPL:pfs:/" + InApps, .. more]);
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        if (path.StartsWith("mc0:/", StringComparison.Ordinal))
        {
            _rig.TheCard.WithFolder("SYS-CONF").WithFile("SYS-CONF/FREEMCB.CNF", Latin1(menu));
        }
        else
        {
            _rig.Set(path, Latin1(menu));
        }

        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + path) + "console_id=0123456789ABCDEF\n";
        var read = Snapshot(_rig.Bay.ConsoleInfo, FileOf(path, menu)) with { Apps = [BayInApps()] };
        await OpenAsync(inner.Length == 0 ? "USB stick in the PS2" : "+OPL", Context(read), inner);
    }

    // OPL may still go by settings nobody can read now, on a card the page found; one the page took for out by such an error has none.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task OplsSettingsOnACardThatCantBeReadMayStillCount(bool pageFoundIt) => RunAsync(async () =>
    {
        const string Settings = "mc1:/OPL/conf_opl.cfg";
        var menu = MenuText("OPL|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF");
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(Disk + "APPS/OPL/OPNPS2LD.ELF", Made(6000, 2));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "console_id=0123456789ABCDEF\n";
        SetupFile[] files = pageFoundIt ? [FileOf(FreeHdBootCnf, menu), FileOf(Settings, "hdd_mode=1\r\napp_mode=1\r\n")] : [FileOf(FreeHdBootCnf, menu)];
        var read = Snapshot(_rig.Bay.ConsoleInfo, files) with
        {
            Card2 = pageFoundIt,
            Card2HasOplFolder = pageFoundIt,
            Apps = [BayInApps(), AppInApps("OPL", "OPL", "OPNPS2LD.ELF")],
        };
        _rig.Bay.PathListStatus = path => path.StartsWith("mc1:", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        _rig.Bay.PathReadStatus = path => path == Settings ? BayWire.StatusIo : 0;
        await OpenAsync("+OPL", Context(read), "APPS");
        _files.Select(["OPL"]);
        await _jobs.DeleteAsync();
        Assert.Equal((!pageFoundIt, !pageFoundIt), (_page.Result!.News.Kind == CardNewsKind.Ok, _rig.Get(Disk + "APPS/OPL/OPNPS2LD.ELF") is null));
    });

    // PS2BBL reads a file on either card. The one on a card the page took for out isn't there, and leaves the other's way sure.
    [Fact]
    public Task ALaunchersFileOnACardThatIsOutLeavesTheOtherSure() => RunAsync(async () =>
    {
        const string Buttons = "mc0:/SYS-CONF/PS2BBL.INI";
        const string OnBadCard = "mc1:/SYS-CONF/PS2BBL.INI";
        const string Ini = "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = hdd0:+OPL:pfs:/" + InApps + "\r\nLK_R3_E1 = hdd0:__common:pfs:/BOOT/BOOT.ELF\r\n";
        var menu = MenuText("Another|hdd0:+OPL:pfs:/" + Started);
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(Disk + Started, Made(3000, 3));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.TheCard.WithFolder("SYS-CONF").WithFile("SYS-CONF/PS2BBL.INI", Latin1(Ini));
        _rig.Bay.ConsoleInfo = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "ps2bbl|" + Buttons, "ps2bbl|" + OnBadCard)
            + "bay=hdd0:+OPL/" + Started + "\nconsole_id=0123456789ABCDEF\n";
        _rig.Bay.PathListStatus = path => path.StartsWith("mc1:", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        _rig.Bay.PathReadStatus = path => path == OnBadCard ? BayWire.StatusIo : 0;
        var read = Snapshot(_rig.Bay.ConsoleInfo, FileOf(FreeHdBootCnf, menu), FileOf(Buttons, Ini)) with { Card2 = false, Apps = [BayInApps()] };
        await OpenAsync("+OPL", Context(read), "mine");
        _files.Select(["BAY.ELF"]);
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Ok, true), (_page.Result!.News.Kind, _rig.Get(Disk + Started) is null));
    });

    // An item starts Loadout Bay's own file, another an OPL whose Apps tab has it: that OPL went, or its settings did.
    [Theory]
    [InlineData("", true)]
    [InlineData("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", false)]
    [InlineData("hdd0:+OPL/conf_opl.cfg", false)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", false)]
    public Task AnOplThePagesOldReadHasDoesntCount(string gone, bool goes) => RunAsync(async () =>
    {
        const string Settings = "hdd0:+OPL/conf_opl.cfg";
        var menu = MenuText("Another|hdd0:+OPL:pfs:/" + Started, "OPL|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF");
        var info = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=hdd0:+OPL/" + Started + "\nconsole_id=0123456789ABCDEF\n";
        const string On = "hdd_mode=1\r\napp_mode=1\r\n";
        _rig.Set(Disk + InApps, Made(3000, 1));
        _rig.Set(Disk + "APPS/Loadout-Bay/title.cfg", Made(45, 2));
        _rig.Set(Disk + "APPS/OPL/OPNPS2LD.ELF", Made(6000, 2));
        _rig.Set(Disk + Started, Made(3000, 3));
        _rig.Set(FreeHdBootCnf, Latin1(menu));
        _rig.Set(Settings, Latin1(On));
        _rig.Bay.ConsoleInfo = info;
        var read = Snapshot(info, FileOf(FreeHdBootCnf, menu), FileOf(Settings, On)) with { Apps = [BayInApps(), AppInApps("OPL", "OPL", "OPNPS2LD.ELF")] };
        await OpenAsync("+OPL", Context(read), "mine");
        if (gone.Length > 0)
        {
            _rig.Remove(gone);
        }

        _files.Select(["BAY.ELF"]);
        await _jobs.DeleteAsync();
        Assert.Equal((goes, goes), (_page.Result!.News.Kind == CardNewsKind.Ok, _rig.Get(Disk + Started) is null));
    });

    // d. A rename whose answer never came, but which was made.
    [Fact]
    public Task AWayRenamedWithoutAnAnswerDoesntCount() => RunAsync(async () =>
    {
        await TwoWaysAsync("mine");
        _files.Select(["BAY.ELF"]);
        _page.Answers = _ => Typed("OLD.ELF");
        (_rig.Bay.HangUpOn, _rig.Bay.HangUpAfterDoing) = ((BayWire.CommandPathRename, 1), true);
        await _jobs.RenameAsync();
        _rig.Bay.HangUpOn = null;
        Assert.Equal(CardNewsKind.Error, _page.Result!.News.Kind);
        Assert.NotNull(_rig.Get(Disk + "mine/OLD.ELF"));
        _page.Answers = _ => FileAnswer.Yes;
        await UpAsync();
        await KeptAsync("APPS", Disk + InApps);
    });

    // One that couldn't be looked at isn't gone: as the only one it would then be free to go.
    [Fact]
    public Task AWayThatCantBeLookedAtStopsTheDelete() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _rig.Remove(Disk + Started);
        _files.Select(["APPS"]);
        _rig.Bay.PathTreeStatus = path => path == Disk + InApps ? BayWire.StatusIo : 0;
        await _jobs.DeleteAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal(CardNewsKind.Error, _page.Result!.News.Kind);
        Assert.NotNull(_rig.Get(Disk + InApps));
    });

    // A rename takes a way as a delete does, and its question was judged by the page's read.
    [Fact]
    public Task TheLastWayKeepsItsName() => RunAsync(async () =>
    {
        await TwoWaysAsync();
        _rig.Remove(Disk + Started);
        _files.Select(["APPS"]);
        _page.Answers = _ => Typed("OLD");
        await _jobs.RenameAsync();
        Assert.Equal(("APPS keeps its name", FilesTexts.LastWay), (_page.Result!.News.Headline, _page.Result.News.Detail));
        Assert.NotNull(_rig.Get(Disk + InApps));
    });

    // So does a menu that no longer starts the one that is left.
    [Fact]
    public Task AMenuWithoutTheLastWayIsntCopied() => RunAsync(async () =>
    {
        var context = await TwoWaysAsync();
        var menu = Path.Combine(_rig.Rig.Beside("from"), "FREEHDB.CNF");
        await File.WriteAllBytesAsync(menu, Latin1(MenuText("Another|hdd0:+OPL:pfs:/" + Started)));
        var place = Place.Of(FreeHdBootCnf)!.Value.Place;
        async Task<CopyToPs2Plan> Plan()
        {
            FolderRead now;
            using (var bay = await _rig.Rig.ConnectAsync(CancellationToken.None))
            {
                now = await FilesReader.ReadFolderAsync(bay, place, "FMCB", CancellationToken.None);
            }

            return await _rig.Runner.PlanCopyToPs2Async(now, PcItems.Walk([menu], CancellationToken.None), context, new Progress<CardNews>(), CancellationToken.None);
        }

        Assert.Empty((await Plan()).LeftOut);
        _rig.Remove(Disk + Started);
        Assert.Equal([FilesTexts.LastWay], (await Plan()).LeftOut.Select(file => file.Reason));
    });

    // ---- Unsaved changes of the other tabs ----

    // OPL reads the stick's settings where the hard disk has none; without them it would read other ones.
    private const string OplSettings = "mass0:/conf_opl.cfg";

    private async Task<SetupSnapshot> WithSettingsAsync()
    {
        _rig.Set(OplSettings, Latin1("hdd_mode=1\r\n"));
        var context = Context(Snapshot(LaunchersInfo("1") + "console_id=0123456789ABCDEF\n", FileOf(OplSettings, "hdd_mode=1\r\n")));
        await OpenAsync("USB stick in the PS2", context);
        return context.Setup;
    }

    private static OplForm Changed(SetupSnapshot setup)
    {
        var form = OplForm.From(setup);
        var changed = form.With(form.Now with { RememberLast = !form.Now.RememberLast });
        Assert.True(changed.CanUndo);
        return changed;
    }

    [Fact]
    public Task ADeleteSaysThatOplsUnsavedChangesGo() => RunAsync(async () =>
    {
        var setup = await WithSettingsAsync();
        _files.Select(["conf_opl.cfg"]);
        _page.Answers = _ => null;
        await _jobs.DeleteAsync();
        Assert.DoesNotContain("unsaved", _page.Asked[^1].Body, StringComparison.Ordinal);
        _page.Unsaved = new UnsavedSetup(Changed(setup), []);
        await _jobs.DeleteAsync();
        Assert.EndsWith(" Your unsaved changes on the OPL's settings tab go too.", _page.Asked[^1].Body, StringComparison.Ordinal);
        Assert.Equal((CardQuestionKind.Warn, true), (_page.Asked[^1].Kind, _page.Asked[^1].CancelIsDefault));

        // A rename takes the file from OPL too; another file's delete doesn't.
        await _jobs.RenameAsync();
        Assert.EndsWith("tab go too.", _page.Asked[^1].Body, StringComparison.Ordinal);
        _files.Select(["a.txt"]);
        await _jobs.DeleteAsync();
        Assert.DoesNotContain("unsaved", _page.Asked[^1].Body, StringComparison.Ordinal);
    });

    // Replaced, OPL's changes go over the new file, as after any read; a menu's don't, unless its file is replaced by the same bytes.
    [Fact]
    public void WhichUnsavedChangesAreDropped()
    {
        const string Menu = "FMCB_CFG_ITEM";
        var text = MenuText("OPL|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", "Mine|mass:/BOOT/MINE.ELF");
        var setup = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, text), FileOf(OplSettings, "hdd_mode=1\r\n"));
        var session = MenuSession.From(Assert.Single(StartupMenus.Of(setup).Menus), setup).Rename(0, Menu);
        Assert.Equal(1, session.Changes);
        var both = new UnsavedSetup(Changed(setup), [session]);
        const string MenuTab = "Your unsaved changes on the Start-up menu tab go too.";
        Assert.Null(FilesTouched.Drops(setup, UnsavedSetup.None, [OplSettings, "hdd0:__sysconf"], None));
        Assert.Null(FilesTouched.Drops(setup, both, ["hdd0:+OPL/ART"], None));
        Assert.Equal(MenuTab, FilesTouched.Drops(setup, both, [FreeHdBootCnf], None));
        Assert.Equal(MenuTab, FilesTouched.Drops(setup, both, [], new Dictionary<string, byte[]?> { [FreeHdBootCnf] = null }));
        Assert.Equal(MenuTab, FilesTouched.Drops(setup, both, [], new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(text + " ") }));
        Assert.Null(FilesTouched.Drops(setup, both, [], new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(text) }));
        Assert.Null(FilesTouched.Drops(setup, both, [], new Dictionary<string, byte[]?> { [OplSettings] = null }));
        Assert.Equal(
            "Your unsaved changes on the OPL's settings and Start-up menu tabs go too.", FilesTouched.Drops(setup, both, [OplSettings, "hdd0:__sysconf/FMCB"], None));
    }

    private static Dictionary<string, byte[]?> None => [];

    // A copy with nothing else to ask asks for that alone, and a Skip keeps the changes.
    [Fact]
    public Task ACopyThatDropsChangesAsksAndASkipKeepsThem() => RunAsync(async () =>
    {
        // OPL started from the stick reads the stick's settings before the hard disk's: a new file there is another one for the tab.
        _rig.Set(Stick + "conf_opl.cfg", Latin1("hdd_mode=1\r\n"));
        var text = MenuText("Mine|mass:/BOOT/MINE.ELF");
        _rig.Set(Stick + "FREEHDB.CNF", Latin1(text));
        var setup = Snapshot(LaunchersInfo("1", "fmcb|mass0:/FREEHDB.CNF") + "console_id=0123456789ABCDEF\n", FileOf("mass0:/FREEHDB.CNF", text));
        await OpenAsync("USB stick in the PS2", Context(setup));
        _page.Unsaved = new UnsavedSetup(null, [MenuSession.From(StartupMenus.Of(Context(setup).Setup).Menus[0], Context(setup).Setup).Rename(0, "Other")]);
        _page.Answers = _ => null;
        await _jobs.AddAsync(_ => [PcFile("FREEHDB.CNF", 40)]);
        var question = Assert.Single(_page.Asked);
        Assert.Contains("Your unsaved changes on the Start-up menu tab go too.", question.Body, StringComparison.Ordinal);
        var yes = question.Show!(FileAnswer.Yes);
        Assert.Contains("go too.", yes.Body, StringComparison.Ordinal);
        Assert.Equal((CardQuestionKind.Warn, true), (yes.Kind, yes.CancelIsDefault));
        var skip = question.Show(new FileAnswer(question.Picker!.Options.Count - 1, 0, string.Empty));
        Assert.DoesNotContain("go too.", skip.Body, StringComparison.Ordinal);
    });

    // A cut change of a menu's file, put back: a hard disk's asks nothing by itself.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PuttingAMenuBackSaysThatItsUnsavedChangesGo(bool unsaved) => RunAsync(async () =>
    {
        var text = MenuText("Mine|mass:/BOOT/MINE.ELF");
        _rig.Set(FreeHdBootCnf + ".bak", Latin1(text));
        _rig.Set(FreeHdBootCnf + ".part", Made(700, 2));
        _rig.Cut(FilesChange.Replace, FreeHdBootCnf, Latin1(text), Made(700, 2));
        var context = Context(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "console_id=0123456789ABCDEF\n", FileOf(FreeHdBootCnf, text)));
        await OpenAsync("+OPL", context);
        var find = await FoundAsync();
        Assert.Null(find.Question);
        _page.Unsaved = new UnsavedSetup(null, unsaved ? [MenuSession.From(StartupMenus.Of(context.Setup).Menus[0], context.Setup).Rename(0, "Other")] : []);
        await _jobs.AnswerAsync(find, FindAction.PutBack);
        if (unsaved)
        {
            Assert.Equal(("Put the earlier version of FREEHDB.CNF back?", "Your unsaved changes on the Start-up menu tab go too."), (_page.Asked[0].Title, _page.Asked[0].Body));
        }

        Assert.Equal((unsaved ? 1 : 0, CardNewsKind.Ok, 1), (_page.Asked.Count, _page.Result!.News.Kind, _page.SetupReads));
        Assert.Equal(Latin1(text), _rig.Get(FreeHdBootCnf));
    });

    // ---- A memory card has no mark ----

    [Fact]
    public Task AStickTakenOutIsSaidBeforeAnyQuestion() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _rig.Bay.PathListStatus = path => path.StartsWith("mass0:", StringComparison.Ordinal) ? BayWire.StatusNoDevice : 0;
        await _jobs.RenameAsync();
        Assert.Empty(_page.Asked);
        Assert.Equal("The USB stick isn't in the PS2 any more", _page.Result!.News.Headline);
        Assert.StartsWith("Nothing was renamed.", _page.Result.News.Detail, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(FilesJobKind.NewFolder)]
    [InlineData(FilesJobKind.CopyToPs2)]
    [InlineData(FilesJobKind.Rename)]
    public Task AnotherCardIsToldByAllOfItsFolder(FilesJobKind kind) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);

        // The file selected is on both.
        _rig.TheCard.Remove("OTHER.TXT");
        _page.Answers = question => Typed(question.Text?.Initial + "X");
        await Press(kind);
        Assert.Empty(_page.Asked);
        Assert.Equal(("Memory card 1 changed since Loadout read it", CardNewsKind.Warn), (_page.Result!.News.Headline, _page.Result.News.Kind));
    });

    // It was put in while the question stood.
    [Fact]
    public Task AnotherCardAfterTheQuestionGetsNoFolder() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _page.Answers = _ =>
        {
            _rig.TheCard.Remove("OTHER.TXT");
            return Typed("Mine");
        };
        await _jobs.NewFolderAsync();
        Assert.Single(_page.Asked);
        Assert.Equal("Memory card 1 changed since Loadout read it", _page.Result!.News.Headline);
        Assert.StartsWith("No folder was made", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Null(_rig.TheCard.Info("Mine"));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task APutItBackOnACardAsksWhereItCantTell(bool another) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        var deleted = _page.Result!;
        if (another)
        {
            _rig.TheCard.Remove("OTHER.TXT");
        }

        _page.Answers = _ => null;
        await _jobs.PutBackAsync(deleted);
        Assert.Equal(another, _page.Asked[^1].Body.Contains(FilesTexts.MayBeAnotherCard, StringComparison.Ordinal));
        Assert.Null(_rig.Get(Card + "NOTE.TXT"));
        _page.Answers = _ => FileAnswer.Yes;
        await _jobs.PutBackAsync(deleted);
        Assert.NotNull(_rig.Get(Card + "NOTE.TXT"));
    });

    // ---- Two jobs on a memory card, the second pressed before the folder is read again ----

    // What the first one did is no other card, whatever the second does.
    [Theory]
    [InlineData(FilesJobKind.Delete, FilesJobKind.Delete)]
    [InlineData(FilesJobKind.Delete, FilesJobKind.NewFolder)]
    [InlineData(FilesJobKind.Delete, FilesJobKind.Rename)]
    [InlineData(FilesJobKind.Delete, FilesJobKind.CopyToPc)]
    [InlineData(FilesJobKind.Rename, FilesJobKind.Delete)]
    [InlineData(FilesJobKind.NewFolder, FilesJobKind.Delete)]
    [InlineData(FilesJobKind.CopyToPs2, FilesJobKind.Delete)]
    public Task TheSecondOfTwoQuickJobsOnACardGoesOn(FilesJobKind first, FilesJobKind second) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        _page.Answers = question => question.Text is null ? FileAnswer.Yes : Typed("NAME" + _page.Asked.Count);
        await Press(first);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        _files.Select(["OTHER.TXT"]);
        await Press(second);
        Assert.Equal((CardNewsKind.Ok, 2), (_page.Result!.News.Kind, _page.Ends));
        Assert.Equal(second is not (FilesJobKind.Delete or FilesJobKind.Rename), _rig.Get(Card + "OTHER.TXT") is not null);
    });

    // What another tab did on the card meanwhile isn't known by name: it is no other card either.
    [Fact]
    public Task AfterAnotherTabsJobOnTheCardAQuickJobGoesOn() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["OTHER.TXT"]);
        _rig.TheCard.Put("SAVE", Made(12, 8), _rig.Bay.PathClock);
        _files.Touched();
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Null(_rig.Get(Card + "OTHER.TXT"));
    });

    // Nor are the .bak a replace leaves, and the .part of a copy that failed.
    [Theory]
    [InlineData(".bak")]
    [InlineData(".part")]
    public Task WhatAJobLeavesBesideItsFileIsItsOwn(string ending) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        await _jobs.AddAsync(_ => [PcFile("NOTE.TXT", 40)]);
        if (ending == ".part")
        {
            _rig.TheCard.Put("NOTE.TXT.part", Made(5, 1), _rig.Bay.PathClock);
        }

        Assert.NotNull(_rig.Get(Card + "NOTE.TXT" + ending));
        _files.Select(["OTHER.TXT"]);
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Null(_rig.Get(Card + "OTHER.TXT"));
    });

    // Also where Cancel stopped that read, and the list is from before.
    [Fact]
    public Task AfterACancelledReadTheNextJobOnACardReadsFirst() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        _files.Cancel();
        _files.Select(["OTHER.TXT"]);
        await _jobs.DeleteAsync();
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Null(_rig.Get(Card + "OTHER.TXT"));
    });

    // Another card put in between the two has what is selected too.
    [Theory]
    [InlineData(FilesJobKind.Delete)]
    [InlineData(FilesJobKind.NewFolder)]
    public Task ACardSwappedBetweenTwoQuickJobsIsSeen(FilesJobKind second) => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        _rig.TheCard.Put("STRANGE", Made(12, 8), _rig.Bay.PathClock);
        _files.Select(["OTHER.TXT"]);
        _page.Answers = question => question.Text is null ? FileAnswer.Yes : Typed("NAME");
        var asked = _page.Asked.Count;
        await Press(second);
        Assert.Equal(("Memory card 1 changed since Loadout read it", asked), (_page.Result!.News.Headline, _page.Asked.Count));
        Assert.NotNull(_rig.Get(Card + "OTHER.TXT"));
    });

    // Del pressed twice on one file: the second has nothing left to be about, and never takes the next one.
    [Fact]
    public Task DelTwiceDeletesOneFile() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        await _jobs.DeleteAsync();
        Assert.Equal((1, 2), (_page.Asked.Count, _page.Ends));
        Assert.Null(_page.Result);
        Assert.NotNull(_rig.Get(Card + "OTHER.TXT"));
        await ReadAgainAsync();
        Assert.Equal(["OTHER.TXT"], _files.Selected);
    });

    [Fact]
    public Task CancelStopsTheWaitForThatRead() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        _files.Select(["OTHER.TXT"]);
        _page.Began = () => _page.Stop!.Cancel();
        await _jobs.DeleteAsync();
        Assert.Equal((1, 2), (_page.Asked.Count, _page.Ends));
        Assert.Null(_jobs.Runs);
        _page.Began = () => { };
        await _jobs.DeleteAsync();
        Assert.Null(_rig.Get(Card + "OTHER.TXT"));
    });

    // A Put it back that sent only a part leaves the card as it leaves it.
    [Fact]
    public Task APutItBackThatSentAPartKnowsTheCardAgain() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT", "OTHER.TXT"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        _rig.Bay.PathWriteStatus = path => path.Contains("OTHER.TXT", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        await _jobs.PutBackAsync(_page.Result!);
        _rig.Bay.PathWriteStatus = null;
        Assert.NotNull(_rig.Get(Card + "NOTE.TXT"));
        Assert.Null(_rig.Get(Card + "OTHER.TXT"));
        await ReadAgainAsync();
        await _jobs.PutBackAsync(_page.Result!);
        Assert.DoesNotContain(FilesTexts.MayBeAnotherCard, _page.Asked[^1].Body, StringComparison.Ordinal);
        Assert.NotNull(_rig.Get(Card + "OTHER.TXT"));
    });

    // One that sent nothing still knows it by the delete.
    [Fact]
    public Task APutItBackThatFailedKnowsTheCardAgain() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await _jobs.PutBackAsync(_page.Result!);
        _connectFails = null;
        Assert.Equal("Nothing was restored", _page.Result!.News.Headline);
        await _jobs.PutBackAsync(_page.Result!);
        Assert.DoesNotContain(FilesTexts.MayBeAnotherCard, _page.Asked[^1].Body, StringComparison.Ordinal);
        Assert.NotNull(_rig.Get(Card + "NOTE.TXT"));
    });

    // Swapped as the delete ended, the card listed then may be the other one.
    [Fact]
    public Task ACardSwappedAsTheDeleteEndedIsntKnownAgain() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _files.Select(["NOTE.TXT"]);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && _rig.Get(Card + "NOTE.TXT") is null)
            {
                _rig.Bay.BeforePathRequest = null;
                _rig.Bay.SwapCard(0, _rig.TheCard);
            }
        };
        await _jobs.DeleteAsync();
        var deleted = _page.Result!;
        await ReadAgainAsync();
        _page.Answers = _ => null;
        await _jobs.PutBackAsync(deleted);
        Assert.Contains(FilesTexts.MayBeAnotherCard, _page.Asked[^1].Body, StringComparison.Ordinal);
    });

    // ---- The end ----

    // An error in the middle of a job, a page that can't begin and one that can't show a line: with a log that fails too.
    [Fact]
    public Task AnErrorInAJobAndInTheLogLeavesNothingStuck() => RunAsync(async () =>
    {
        (_expectsUnexpected, _unexpectedFails) = (true, true);
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        await _jobs.CopyToPcAsync(_ => throw new InvalidOperationException("No."));
        Assert.Equal((1, null), (_page.Ends, _jobs.Runs));
        await _jobs.StopAsync();
    });

    [Fact]
    public Task APageThatFailsToBeginLeavesNothingStuck() => RunAsync(async () =>
    {
        _expectsUnexpected = true;
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Began = () =>
        {
            _page.IsBusy = false;
            throw new InvalidOperationException("The window.");
        };
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal((0, null), (_page.Ends, _jobs.Runs));
        _page.Began = () => { };
        _files.Busy = false;
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    // The page's own Cancel hears nothing of it either.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ALineThatCantBeShownDoesntEndTheWaitBeforeTheJob(bool closes) => RunAsync(async () =>
    {
        _expectsUnexpected = true;
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        Task? stopped = null;
        _page.Answers = _ => null;
        _page.Shown = () =>
        {
            if (stopped is null)
            {
                stopped = Task.CompletedTask;
                _page.Shown = () => throw new InvalidOperationException("The window.");
                if (closes)
                {
                    stopped = _jobs.StopAsync();
                }
                else
                {
                    _page.Stop!.Cancel();
                }

                _page.Shown = () => { };
            }
        };
        await _jobs.DeleteAsync();
        await stopped!;
        Assert.Equal((1, null), (_page.Ends, _jobs.Runs));
    });

    // Whatever the window's part meets, the tab is free again and closing goes on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnErrorAtTheEndLeavesNothingStuck(bool logFails) => RunAsync(async () =>
    {
        _expectsUnexpected = true;
        _unexpectedFails = logFails;
        _rig.Set(Disk + "VMC/card.bin", Made(20, 1));
        await OpenAsync("+OPL", inner: "VMC");
        _files.Select(["card.bin"]);
        _page.EndFails = true;
        var job = _jobs.DeleteAsync();
        await _jobs.StopAsync();
        await job;
        Assert.Null(_jobs.Runs);
        _page.EndFails = false;
        _files.Open(string.Empty);
        await Until(() => _files.ShowsFolder && Names.Contains("song.mp3"));
        _files.Select(["song.mp3"]);
        await _jobs.CopyToPcAsync(_ => _rig.Rig.To);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
    });

    [Fact]
    public Task CancelsTooltipIsThereAsThePageHearsOfTheJob() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        var (began, ended) = (string.Empty, "x");
        _page.Began = () => began = _jobs.CancelTip;
        _page.HasEnded = () => ended = _jobs.CancelTip;
        await _jobs.CopyToPcAsync(_ => null);
        Assert.Equal((FilesTexts.CancelJobTip(FilesJobKind.CopyToPc), string.Empty), (began, ended));
    });

    // Also while the step it ends writes a memory card.
    [Fact]
    public void StoppingKeepsTheCardsSentence()
    {
        var line = new CardNews(CardNewsKind.Busy, "Renaming a to b", "x");
        Assert.EndsWith("half done.", FilesTexts.Stopping(line, card: false).Detail, StringComparison.Ordinal);
        Assert.EndsWith("half done. Leave the card in the PS2, and the PS2 on, until it's done.", FilesTexts.Stopping(line, card: true).Detail, StringComparison.Ordinal);
    }

    // Pressed before the first question: nothing is asked, and a cut change isn't answered with a no either.
    [Fact]
    public Task ACancelBeforeAQuestionIsNoAnswerToIt() => RunAsync(async () =>
    {
        _rig.TheCard.WithFile("BOOT.ELF", Made(1234, 5));
        _rig.Cut(FilesChange.Write, Card + "BOOT.ELF", null, Made(7000, 2));
        await OpenAsync("Memory card 1");
        var find = await FoundAsync();
        _page.Began = () => _page.Stop!.Cancel();
        await _jobs.AnswerAsync(find, FindAction.AskThenLeave);
        Assert.Empty(_page.Asked);
        Assert.Single(_putRights.Finds);
    });

    // Records that can't be read don't say that a change is answered: its bar stays.
    [Fact]
    public Task ACutChangeStaysWhereTheRecordsCantBeRead() => RunAsync(async () =>
    {
        CutReplace(Disk);
        await OpenAsync("+OPL");
        var find = await FoundAsync();
        _rig.Rig.BreakRecords();
        await _jobs.AnswerAsync(find, FindAction.PutBack);
        Assert.NotEqual(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Single(_putRights.Finds);
    });

    // It ended while another tab was shown: the folder is read as this one is shown again.
    [Fact]
    public Task AJobThatEndedOnAnotherTabIsSeenOnTheWayBack() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.Answers = _ =>
        {
            _files.Show(false);
            return FileAnswer.Yes;
        };
        await _jobs.DeleteAsync();
        Assert.Contains("a.txt", Names);
        _files.Show(true);
        await ReadAgainAsync();
        Assert.Equal(["APPS", "b.txt", "c.txt"], Names);
        Assert.Equal(["b.txt"], _files.Selected);
    });

    [Fact]
    public Task AnEmptyFolderAddedToAppsIsAChangeOfThem() => RunAsync(async () =>
    {
        _rig.Set(Disk + "APPS/x/title.cfg", Made(10, 1));
        await OpenAsync("+OPL", inner: "APPS");
        var folder = Directory.CreateDirectory(Path.Combine(_rig.Rig.Beside("from"), "Empty")).FullName;
        await _jobs.AddAsync(_ => [folder]);
        Assert.Equal((1, 1), (_page.SetupReads, _page.AppReads));
    });

    [Fact]
    public Task AFolderHasNoEarlierVersion() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["APPS"]);
        await _jobs.RestoreVersionAsync();
        Assert.Equal(1, _page.Ends);
        Assert.Null(_page.Result);
    });

    // The folder couldn't be read after the job; the next one opened is a person's own, with its own news.
    [Fact]
    public Task WhatAJobLeftToSelectIsForItsFolderAlone() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt"]);
        _page.HasEnded = () => _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await _jobs.DeleteAsync();
        await Until(() => _files.Pane.Card is not null);
        _connectFails = null;
        _rig.Remove(Stick + "APPS/BOOT.ELF");
        _rig.Bay.PathFolders.Remove("mass0:/APPS");
        _files.Open("APPS");
        await Until(() => _files.ShowsFolder);
        Assert.Single(_said);
        Assert.Empty(_files.Selected);
    });

    // ---- What Loadout Bay asks of every delete in OPL's partition ----

    [Fact]
    public Task ARenameInOplsPartitionSaysNothingOfDeleting() => RunAsync(async () =>
    {
        _rig.Set(Disk + "MY/a", Made(10, 1));
        _rig.Bay.Verdicts = _ => new(BayPathClass.Confirm, FilesTexts.OutsideApps);

        // A look into a folder gives that reason too.
        var last = 0u;
        _rig.Bay.BeforePathRequest = (command, _) => last = command;
        _rig.Bay.Guard = (_, confirmed) => last == BayWire.CommandPathTree && !confirmed ? (BayWire.StatusCancelled, FilesTexts.OutsideApps) : (0, string.Empty);
        await OpenAsync("+OPL");
        foreach (var (name, to) in new[] { ("song.mp3", "tune.mp3"), ("MY", "MINE") })
        {
            _files.Select([name]);
            _page.Answers = _ => Typed(to);
            await _jobs.RenameAsync();
            await ReadAgainAsync();
            Assert.Equal("Renamed " + name + " to " + to, _page.Result!.News.Headline);
            Assert.Equal((string.Empty, CardQuestionKind.Question, false), (_page.Asked[^1].Body, _page.Asked[^1].Kind, _page.Asked[^1].CancelIsDefault));
        }

        Assert.Equal((2, 0), (_page.Asked.Count, _page.AppReads));
        _page.Answers = _ => null;
        await _jobs.DeleteAsync();
        Assert.Equal(["MINE · a folder, 1 file, 10 bytes"], _page.Asked[^1].Items);
    });

    // A file on the stick that replaces a small one takes as long as its own size, until this session has measured a quicker way.
    [Fact]
    public Task AReplaceTellsTheTimeOfWhatIsSent() => RunAsync(async () =>
    {
        _rig.Rig.PutSize(Stick + "film.mkv", 1 << 20);
        await OpenStickAsync();
        var film = Path.Combine(_rig.Rig.Beside("from"), "film.mkv");
        await File.WriteAllBytesAsync(film, []);
        var items = new PcItems([new PcItem(-1, film, "film.mkv", false, 150L << 20, DateTime.UtcNow)], []);
        async Task<string> Body()
        {
            FolderRead into;
            using (var bay = await _rig.Rig.ConnectAsync(CancellationToken.None))
            {
                into = await FilesReader.ReadFolderAsync(bay, Place.Stick, string.Empty, CancellationToken.None);
            }

            return (await _rig.Runner.PlanCopyToPs2Async(into, items, Context(), new Progress<CardNews>(), CancellationToken.None)).Question!.Body;
        }

        Assert.Contains("This takes about 7 minutes", await Body(), StringComparison.Ordinal);

        // PCSX2 sent 60 MB in 9 seconds: four times the table's speed is the most it counts, 100 seconds, which is told from two minutes on.
        _rig.Rig.Time.Learn(TransferWay.ToStick, 60L << 20, 1, TimeSpan.FromSeconds(9));
        Assert.DoesNotContain("This takes", await Body(), StringComparison.Ordinal);
    });

    private FileCommandState Button(FileCommand command) => _files.Actions.Buttons.Single(button => button.Command == command);

    [Fact]
    public Task AnotherPs2HasSpeedsOfItsOwn() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var time = _files.Time;
        _files.ShowRead(Context());
        Assert.Same(time, _files.Time);
        _files.ShowRead(Context(Snapshot(_rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal))));
        Assert.NotSame(time, _files.Time);
        await Until(() => _files.Pane.Card is not null);
    });

    // ---- Changes that were cut short ----

    // Found as the tab has them, after a Connect.
    private async Task<FilesFind> FoundAsync()
    {
        await _putRights.LookAsync("ps2", _rig.Key);
        return Assert.Single(_putRights.Finds);
    }

    private void CutReplace(string root)
    {
        _rig.Set(root + "BOOT.ELF.bak", Made(5000, 1));
        _rig.Set(root + "BOOT.ELF.part", Made(7000, 2));
        _rig.Cut(FilesChange.Replace, root + "BOOT.ELF", Made(5000, 1), Made(7000, 2));
    }

    [Fact]
    public Task ACutChangeIsPutBackAndAnswered() => RunAsync(async () =>
    {
        CutReplace(Disk);
        await OpenAsync("+OPL");
        var find = await FoundAsync();
        await _jobs.AnswerAsync(find, FindAction.PutBack);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(Made(5000, 1), _rig.Get(Disk + "BOOT.ELF"));
        Assert.Empty(_putRights.Finds);
        Assert.Empty(_rig.Open);
        await ReadAgainAsync();
        Assert.Contains("BOOT.ELF", Names);
    });

    // It stays in the bar: the PS2 wasn't there.
    [Fact]
    public Task ACutChangeThatCouldntBePutBackStays() => RunAsync(async () =>
    {
        CutReplace(Disk);
        await OpenAsync("+OPL");
        var find = await FoundAsync();
        _connectFails = new LoadoutBayException("Off.") { Unreachable = true };
        await _jobs.AnswerAsync(find, FindAction.PutBack);
        Assert.Equal("Nothing was restored", _page.Result!.News.Headline);
        Assert.Single(_putRights.Finds);
        Assert.Single(_rig.Open);
    });

    [Fact]
    public Task ACutChangeIsLeft() => RunAsync(async () =>
    {
        CutReplace(Disk);
        await OpenAsync("+OPL");
        await _jobs.AnswerAsync(await FoundAsync(), FindAction.Leave);
        Assert.Empty(_page.Asked);
        Assert.Empty(_putRights.Finds);
        Assert.Empty(_rig.Open);
        Assert.NotNull(_rig.Get(Disk + "BOOT.ELF.bak"));
    });

    // A folder's delete cut short: its files come back by Add's own plan, and that ends it.
    [Fact]
    public Task ACutDeleteIsPutBackAndAnswered() => RunAsync(async () =>
    {
        _rig.Set(Disk + "CFG/a.cfg", Made(10, 1));
        _rig.Set(Disk + "CFG/b.cfg", Made(20, 2));
        await OpenAsync("+OPL");
        _files.Select(["CFG"]);
        await _jobs.DeleteAsync();
        await ReadAgainAsync();
        var restore = _page.Result!.Restore!;
        _rig.Set(Disk + "CFG/b.cfg", Made(20, 2));
        _rig.Rig.Records.Open(new FilesRecord(
            0, _rig.Key, FilesChange.Delete, Disk + "CFG", null, null, null, null, null, 2, restore.Batch, DateTimeOffset.UtcNow, PlaceMark.None));
        var find = await FoundAsync();
        Assert.NotNull(find.Restore);
        await _jobs.AnswerAsync(find, FindAction.PutBack);
        Assert.Equal((true, 0), (_page.Result!.Sent, _putRights.Finds.Count));
        Assert.Equal(Made(10, 1), _rig.Get(Disk + "CFG/a.cfg"));
        Assert.Empty(_rig.Open);
    });

    // A card nothing tells of: a no isn't asked again in this session, and the change stays recorded.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ACardNothingTellsOfIsAskedAbout(bool yes) => RunAsync(async () =>
    {
        _rig.TheCard.WithFile("BOOT.ELF", Made(1234, 5));
        _rig.Cut(FilesChange.Write, Card + "BOOT.ELF", null, Made(7000, 2));
        await OpenAsync("Memory card 1");
        var find = await FoundAsync();
        Assert.True(find.Unsure);
        var button = FindsBar.ButtonsOf(find)[0];
        Assert.Equal(FindAction.AskThenLeave, button.Action);
        _page.Answers = _ => yes ? FileAnswer.Yes : null;
        await _jobs.AnswerAsync(find, button.Action);
        Assert.Equal(find.Question!.Title, Assert.Single(_page.Asked).Title);
        Assert.Empty(_putRights.Finds);
        Assert.Equal(yes ? 0 : 1, _rig.Open.Count);
        Assert.Equal(yes, _page.Result is not null);
    });

    [Fact]
    public Task AFindIsCheckedAndTheBarSaysWhatItCameTo() => RunAsync(async () =>
    {
        CutReplace(Disk);
        await OpenAsync("+OPL");
        var find = await FoundAsync();
        var asks = find with { Check = TimeSpan.FromMinutes(1), RestoresVersion = false };
        _putRights.Replace(find, asks);
        await _jobs.AnswerAsync(asks, FindAction.Check);
        Assert.Null(_page.Result);
        var now = Assert.Single(_putRights.Finds);
        Assert.Equal((true, null), (now.RestoresVersion, now.Check));
        Assert.Equal(FindAction.PutBack, _files.Bar!.Buttons[0].Action);
    });

    // F9 of the big test: the files are only counted, and nobody has said yes.
    [Fact]
    public Task NothingIsCalledDeletingBeforeTheYes() => RunAsync(async () =>
    {
        for (var i = 0; i < 40; i++)
        {
            _rig.Set(Stick + "CFG/" + i, Made(10, i));
        }

        await OpenStickAsync();
        _files.Select(["CFG"]);
        var before = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && before == 0)
            {
                // The walk through the folder takes a while.
                _clock.Advance(FilesBrowser.SaidAfter);
                Thread.Sleep(100);
            }
        };
        _page.Answers = _ =>
        {
            before = _page.Lines.Count;
            return FileAnswer.Yes;
        };

        await _jobs.DeleteAsync();

        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.True(before > 0);
        Assert.All(_page.Lines.Take(before), line => Assert.Equal("Looking at files", line.News.RailLine));
        Assert.StartsWith("Deleting files", _page.Lines[^1].News.RailLine, StringComparison.Ordinal);
        Assert.All(_page.Lines.Skip(before), line => Assert.NotEqual("Looking at files", line.News.RailLine));
    });

    // ---- The words ----

    // The file it is at of up to 999; from 1,000 on how many there are, as the percentage says how far it is and both numbers don't fit the rail.
    [Theory]
    [InlineData(0, 1, "Copying files")]
    [InlineData(2, 12, "Copying 3 of 12")]
    [InlineData(12, 12, "Copying 12 of 12")]
    [InlineData(998, 999, "Copying 999 of 999")]
    [InlineData(1044, 2000, "Copying 2,000 files")]
    public void TheRailCountsTheFilesOfACopy(int behind, int files, string line) => Assert.Equal(line, FilesTexts.CopyingRail(behind, files));

    [Theory]
    [InlineData(FilesJobKind.Delete, null, "Looking at files")]
    [InlineData(FilesJobKind.CopyToPs2, null, "Looking at files")]
    [InlineData(FilesJobKind.RemovePartition, "Reading files", "Reading files")]
    [InlineData(FilesJobKind.Check, null, "Checking a file")]
    [InlineData(FilesJobKind.MoveOpl, null, "OPL's partition")]
    public void BeforeAYesTheRailSaysOnlyThatItLooks(FilesJobKind kind, string? told, string line) => Assert.Equal(line, FilesTexts.Rail(kind, told, null, begun: false));

    [Theory]
    [InlineData(FilesJobKind.CopyToPc, null, null, "Copying files")]
    [InlineData(FilesJobKind.CopyToPs2, "Copying 3 of 12", 42.9, "Copying 3 of 12 · 42%")]
    [InlineData(FilesJobKind.NewFolder, null, null, "Making a folder")]
    [InlineData(FilesJobKind.Rename, null, null, "Renaming")]
    [InlineData(FilesJobKind.Delete, null, 100.0, "Deleting files · 100%")]
    [InlineData(FilesJobKind.RestoreVersion, null, null, "Restoring a file")]
    [InlineData(FilesJobKind.PutBack, null, 0.0, "Restoring files · 0%")]
    [InlineData(FilesJobKind.Check, null, null, "Checking a file")]
    public void TheRailSaysWhatRunsAndHowFar(FilesJobKind kind, string? told, double? percent, string line) =>
        Assert.Equal(line, FilesTexts.Rail(kind, told, percent));

    [Fact]
    public void EachJobHasItsWordsForCancelAndClosing()
    {
        Assert.All(Enum.GetValues<FilesJobKind>(), kind =>
        {
            Assert.EndsWith(".", FilesTexts.CancelJobTip(kind), StringComparison.Ordinal);
            var alone = FilesTexts.Closing(kind, null, begun: false);
            Assert.EndsWith("?", alone.Title, StringComparison.Ordinal);

            // What the PS2 goes on with by itself, closing doesn't stop.
            Assert.Matches(kind == FilesJobKind.WatchOpl ? "^Loadout is [^.]+\\. The PS2 goes on by itself\\. " : "^Loadout is [^.]+\\. Closing stops it\\. ", FilesTexts.ClosingWhile(kind, alone));
            Assert.EndsWith(alone.Body, FilesTexts.ClosingWhile(kind, alone), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("hdd0:+OPL/conf_opl.cfg", true, false)]
    [InlineData("hdd0:+OPL/conf_opl.cfg.bak", false, false)]
    [InlineData("hdd0:+OPL/APPS/x/BOOT.ELF", true, false)]
    [InlineData("hdd0:+OPL", true, true)]
    [InlineData("hdd0:+OPL/vmc", false, true)]
    [InlineData("hdd0:+OPL/VMC/card.bin", false, true)]
    [InlineData("hdd0:+OPL/ART/x.png", false, false)]
    [InlineData("hdd0:+OPL/mine/BAY.ELF", true, false)]
    [InlineData("hdd0:+OPL/mine", true, false)]
    [InlineData("hdd0:+OPL/mine/other", false, false)]
    [InlineData("mass0:/BAY/loadout-bay.elf", true, false)]
    [InlineData("mass0:/BAY", true, false)]
    [InlineData("mass0:/BAY/other", false, false)]
    [InlineData("hdd0:__sysconf", true, false)]
    [InlineData("mc0:/OPL/conf_opl.cfg", true, true)]
    [InlineData("mc1:/x", false, true)]
    [InlineData("mc1:/OPL", true, true)]
    [InlineData("mass0:/VMC/x.bin", false, false)]
    [InlineData("mass0:/film.mkv", false, false)]
    public void WhatElseAChangeMadeOld(string path, bool setup, bool cards)
    {
        var read = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=hdd0:+OPL/mine/BAY.ELF\n", FileOf(FreeHdBootCnf, MenuText("Loadout Bay|mass:/BAY/loadout-bay.elf")), FileOf("hdd0:+OPL/conf_opl.cfg", "x"));
        Assert.Equal((setup, cards), (FilesTouched.Setup(read, [path]), FilesTouched.Cards(read, [path])));
        Assert.Equal((false, false), (FilesTouched.Setup(read, []), FilesTouched.Cards(read, [])));
    }

    // The rule about the last way to start Loadout Bay takes an item for a copy the read saw missing for none: such a copy put back, or one
    // deleted, makes the read old; any other file in a listed folder doesn't.
    [Theory]
    [InlineData("mass0:/BAY/loadout-bay.elf", true)]
    [InlineData("mass0:/bay/LOADOUT-BAY.ELF", true)]
    [InlineData("mass0:/BAY", true)]
    [InlineData("mass0:/NEW/loadout-bay.elf", true)]
    [InlineData("mass0:/BAY/film.mkv", false)]
    [InlineData("mass0:/BAYOU", false)]
    [InlineData("mass0:/OTHER/loadout-bay.elf", false)]
    public void ACopyOfLoadoutBayInAListedFolderMakesTheReadOld(string path, bool setup)
    {
        var read = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "x")) with
        {
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase) { ["mass0:/BAY"] = [], ["mass0:/NEW"] = null },
        };
        Assert.Equal(setup, FilesTouched.Setup(read, [path]));
    }

    // PS2 Setup, as a job sees it.
    private sealed class Page(FilesJobsTests test) : IFilesPage
    {
        public List<FileQuestion> Asked { get; } = [];

        public Func<FileQuestion, FileAnswer?> Answers { get; set; } = _ => FileAnswer.Yes;

        public List<(CardNews News, bool CanStop)> Lines { get; } = [];

        public List<string> Wrong { get; } = [];

        public Func<bool> SetupRead { get; set; } = () => true;

        public UnsavedSetup Unsaved { get; set; } = UnsavedSetup.None;

        public Action Began { get; set; } = () => { };

        public Action Shown { get; set; } = () => { };

        public Action HasEnded { get; set; } = () => { };

        public bool EndFails { get; set; }

        public CancellationTokenSource? Stop { get; private set; }

        public FilesResult? Result { get; private set; }

        public bool IsBusy { get; set; }

        public int Begins { get; private set; }

        public int Ends { get; private set; }

        public int SetupReads { get; private set; }

        public int CardReads { get; private set; }

        public int AppReads { get; private set; }

        public int DiskReads { get; private set; }

        public CancellationTokenSource? Begin()
        {
            if (IsBusy)
            {
                return null;
            }

            (Result, IsBusy, test._files.Busy) = (null, true, true);
            Begins++;
            Stop = new CancellationTokenSource();
            Began();
            return Stop;
        }

        public void Shows(CardNews line, bool canStop)
        {
            Must(IsBusy, "A busy line while nothing ran.");
            Must(line.Kind == CardNewsKind.Busy && line.RailLine is not null, "Not a busy line with the rail's in it.");
            Lines.Add((line, canStop));
            Shown();
        }

        public FileAnswer? Ask(FileQuestion question)
        {
            // The job's own: beside a job, the tab may still read the places' free room, in the background, and gives way.
            Must(test._rig.Rig.Turn.Holder is null or BayUse.Files, "A question with a connection open.");
            Asked.Add(question);
            return Answers(question);
        }

        public Task<bool> ReadSetupAsync()
        {
            SetupReads++;
            return Task.FromResult(SetupRead());
        }

        public void CardsChanged()
        {
            Must(!IsBusy, "The cards were read before the job ended.");
            CardReads++;
        }

        public void AppsChanged()
        {
            Must(!IsBusy, "The Apps page was told before the job ended.");
            AppReads++;
        }

        public ListedPs2? DiskOf { get; private set; }

        public void DiskChanged(ListedPs2 ps2)
        {
            DiskOf = ps2;
            Must(!IsBusy, "The other pages were told before the job ended.");
            DiskReads++;
        }

        public List<IReadOnlyList<string>> Installs { get; } = [];

        public void Install(IReadOnlyList<string> games)
        {
            Must(!IsBusy, "Install was told before the job ended.");
            Installs.Add(games);
        }

        public void Ended(FilesResult? result, bool logged)
        {
            // What the page isn't asked to log is in the log.
            Must(result is null || !logged || test._rig.Rig.Log.Recent.Any(line => line.Contains(result.News.Headline, StringComparison.Ordinal)), "The log: " + logged + ", " + result?.News.Headline);
            Must(IsBusy, "Ended twice.");
            Ends++;
            (Result, IsBusy, test._files.Busy) = (result, false, false);
            HasEnded();
            if (EndFails)
            {
                throw new InvalidOperationException("The window.");
            }
        }

        private void Must(bool holds, string wrong)
        {
            if (!holds)
            {
                Wrong.Add(wrong);
            }
        }
    }
}
