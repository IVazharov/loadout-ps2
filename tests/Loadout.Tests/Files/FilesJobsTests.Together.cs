using System.Runtime.InteropServices;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using static Loadout.Files.PutRightRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>What one part of the Files tab does while another is at work: closing's question, a drop, a delete's second question, partitions, a stick pulled out.</summary>
public sealed partial class FilesJobsTests
{
    // The clients made for the jobs, as each is made.
    private Action<LoadoutBayClient> _connected = _ => { };

    // What a delete of a damaged file and two whole ones says of it: the file, and whether the disk reads it only on the connection after.
    private async Task WithADamagedFileAsync(bool goodOnTheNext = false)
    {
        _rig.Set(Disk + "film.mkv", Made(40, 6));
        _rig.Set(Disk + "tune.mp3", Made(45, 7));
        await OpenAsync("+OPL");
        _files.Select(["film.mkv", "song.mp3", "tune.mp3"]);
        var asked = 0;
        _rig.Bay.PathReadStatus = path => path == Disk + "song.mp3" && !(goodOnTheNext && asked++ > 0) ? BayWire.StatusIo : 0;
    }

    // ---- Closing's question and a delete's second one, about files that can't be read ----

    // Two questions never stand over each other: the delete waits before it asks, and closing ends it with nothing asked and nothing gone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ADamagedFileIsNotAskedAboutOverClosingsQuestion(bool closes) => RunAsync(async () =>
    {
        await WithADamagedFileAsync();
        var asks = new TaskCompletionSource();
        _page.Shown = () =>
        {
            if (_page.Asked.Count == 1 && asks.TrySetResult())
            {
                _jobs.Hold();
            }
        };
        var job = _jobs.DeleteAsync();
        await asks.Task;
        await Until(() => _rig.Bay.PathRequests.Any(request => request.Command == BayWire.CommandPathRead && request.Path == Disk + "song.mp3"));
        await Task.Delay(300);
        Assert.Equal((1, false), (_page.Asked.Count, job.IsCompleted));
        Assert.Equal("Nothing is deleted yet.", _jobs.ClosingAlone!.Body[..23]);
        if (closes)
        {
            await _jobs.StopAsync();
        }
        else
        {
            _jobs.GoOn();
        }

        await job;
        Assert.Equal(closes ? 1 : 2, _page.Asked.Count);
        Assert.Equal(closes, _rig.Get(Disk + "song.mp3") is not null);
        Assert.Equal(closes, _rig.Get(Disk + "film.mkv") is not null);
        Assert.Equal(!closes, _page.Result!.News.Kind == CardNewsKind.Ok);
        Assert.Null(_jobs.ClosingAlone);
    });

    // Between the two questions the files are read once more, which counts them: none of them is deleted.
    [Fact]
    public Task BeforeTheSecondAnswerClosingSaysThatNothingIsDeleted() => RunAsync(async () =>
    {
        await WithADamagedFileAsync();
        var said = new List<(int Asked, string Body)>();
        _page.Shown = () => said.Add((_page.Asked.Count, _jobs.ClosingAlone?.Body ?? string.Empty));
        _page.Answers = _ =>
        {
            said.Add((_page.Asked.Count - 1, _jobs.ClosingAlone?.Body ?? string.Empty));
            return FileAnswer.Yes;
        };
        await _jobs.DeleteAsync();
        Assert.Equal((2, CardNewsKind.Ok), (_page.Asked.Count, _page.Result!.News.Kind));
        var before = said.Where(line => line.Asked < 2).Select(line => line.Body).Distinct().ToList();
        Assert.All(before, body => Assert.StartsWith("Nothing is deleted yet.", body, StringComparison.Ordinal));
        Assert.Contains("Nothing is deleted yet.", before);
        Assert.Contains(said, line => line.Asked == 2 && line.Body.StartsWith("1 of 3 files is deleted.", StringComparison.Ordinal));
    });

    // The disk's error ended the first connection: closing's wait keeps the one made after it.
    [Fact]
    public Task ADeleteHeldAfterADisksErrorKeepsTheNewConnection() => RunAsync(async () =>
    {
        await WithADamagedFileAsync(goodOnTheNext: true);
        var connections = _rig.Rig.Connections;
        var asks = AsksAsTheFirstGoes();
        var job = _jobs.DeleteAsync();
        await asks;
        var (hellos, made) = (Hellos(), _rig.Rig.Connections);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(50);
            _rig.Rig.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        await Until(() => Hellos() > hellos);
        Assert.False(job.IsCompleted);
        _jobs.GoOn();
        await job;
        Assert.Equal((CardNewsKind.Ok, 1), (_page.Result!.News.Kind, _page.Asked.Count));
        Assert.Null(_rig.Get(Disk + "tune.mp3"));
        Assert.True(made > connections + 2, "The disk's error made no new connection.");

        int Hellos() => _rig.Bay.Commands.Count(command => command == BayWire.CommandHello);
    });

    // ---- A drop ----

    // The delete still runs under its second question, also to a drop whose question the window doesn't tell.
    [Fact]
    public Task NothingIsDroppedUnderADeletesSecondQuestion() => RunAsync(async () =>
    {
        await WithADamagedFileAsync();
        var drops = new List<(DropAnswer List, DropAnswer Place, bool Done)>();
        _page.Answers = _ =>
        {
            var drop = _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("new.txt")]);
            drops.Add((_files.DragOver(null, OneFile), _files.DragOverPlace(RowOf("+MEDIA"), OneFile), drop.IsCompletedSuccessfully));
            return FileAnswer.Yes;
        };
        await _jobs.DeleteAsync();
        var waits = new DropAnswer(false, CardTexts.WaitForPage);
        Assert.Equal([(waits, waits, true), (waits, waits, true)], drops);
        Assert.Equal((1, 2, CardNewsKind.Ok), (_page.Begins, _page.Asked.Count, _page.Result!.News.Kind));
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
    });

    [Fact]
    public Task WhileAGameInstallsADragIsToldSo() => RunAsync(() =>
    {
        _files.Show(true);
        _files.ShowNoRead(NoFolder.Installing);
        var no = new DropAnswer(false, "Can't copy here: The PS2 is installing a game.");
        Assert.Equal((no, no), (_files.DragOver(null, OneFile), _files.DragOverPlace(null, OneFile)));
        return Task.CompletedTask;
    });

    // The drive may look for a bad sector of the file replaced for minutes: the copy it keeps of it on this PC waits for that, as every read of the hard disk's files does.
    [Fact]
    public Task ADropWaitsForASlowSpotOfTheFileItReplaces() => RunAsync(async () =>
    {
        const string Boot = Disk + "APPS/BOOT.ELF";
        _rig.Set(Boot, Made(40, 6));
        await OpenAsync("+OPL");
        var slow = 0;
        _rig.Bay.Takes = (command, path) =>
        {
            if (command != BayWire.CommandPathRead || path != Boot)
            {
                return TimeSpan.Zero;
            }

            slow++;
            return TimeSpan.FromSeconds(100);
        };
        await _jobs.DropAsync(new DropInto(new Place(PlaceKind.Partition, "+OPL"), "APPS"), [PcFile("BOOT.ELF", 77)]);
        Assert.NotEqual(0, slow);
        Assert.Equal((CardNewsKind.Ok, 1), (_page.Result!.News.Kind, _page.Asked.Count));
        Assert.Equal((77, 40), (_rig.Get(Boot)!.Length, _rig.Get(Boot + ".bak")!.Length));
    });

    // Windows may tell a read stopped just as it begins by its own error: closing during a drop's look at its folder is a stop all the same.
    [Fact]
    public Task ClosingWhileADropLooksAtItsFolderIsAStop() => RunAsync(async () =>
    {
        await OpenStickAsync();
        LoadoutBayClient? client = null;
        _connected = made => client = made;
        using var looks = new ManualResetEventSlim();
        using var answers = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathBrowse && path == Stick + "APPS")
            {
                looks.Set();
                answers.Wait(Limit);
            }
        };
        var drop = _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("new.txt")]);
        await Until(() => looks.IsSet);

        // Told first, as the last to ask: the read ends by the error before it hears of the stop.
        var cancelled = false;
        using var first = _page.Stop!.Token.Register(() =>
        {
            cancelled = CancelIoEx(client!.Socket.SafeHandle, 0);
            SpinWait.SpinUntil(() => _rig.Rig.Turn.Holder is null, TimeSpan.FromSeconds(10));
        });
        var stops = _jobs.StopAsync();
        answers.Set();
        await stops;
        await drop;
        Assert.True(cancelled, "The read wasn't under way.");
        Assert.Equal(FilesTexts.StoppedBefore, _page.Result!.News);
        Assert.Empty(_page.Asked);
        Assert.Null(_rig.Get(Stick + "APPS/new.txt"));
    });

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeHandle file, nint overlapped);

    // ---- The stick or a card pulled out, and what is marked read-only on the stick ----

    private const string Marked = " is marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";

    // A file that is both, damaged and marked: the mark keeps it from being deleted at all, so nobody is asked to do without its copy. Also
    // where a PC marked it as the first question stood.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ADamagedFileMarkedReadOnlyIsOffByItsMark(bool meanwhile) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt"]);
        _rig.Bay.PathReadStatus = path => path == Stick + "a.txt" ? BayWire.StatusIo : 0;
        void Marks() => _rig.Bay.MarkedReadOnly.Add(Stick + "a.txt");
        if (!meanwhile)
        {
            Marks();
        }

        _page.Answers = _ =>
        {
            Marks();
            return FileAnswer.Yes;
        };
        await _jobs.DeleteAsync();
        Assert.Equal(meanwhile ? ["Delete 2 items from the PS2?"] : [], _page.Asked.Select(question => question.Title));
        Assert.Equal((CardNewsKind.Warn, "Nothing was deleted", "a.txt" + Marked), (_page.Result!.News.Kind, _page.Result.News.Headline, _page.Result.News.Detail));
        Assert.NotNull(_rig.Get(Stick + "a.txt"));
        Assert.NotNull(_rig.Get(Stick + "b.txt"));

        // The mark off, it is a damaged file as any other, and what went after it has its copy.
        _rig.Bay.MarkedReadOnly.Clear();
        _page.Asked.Clear();
        _page.Answers = _ => FileAnswer.Yes;
        _files.Select(["a.txt", "b.txt"]);
        await _jobs.DeleteAsync();
        Assert.Equal((2, CardNewsKind.Ok), (_page.Asked.Count, _page.Result!.News.Kind));
        Assert.Null(_rig.Get(Stick + "a.txt"));
        Assert.Null(_rig.Get(Stick + "b.txt"));
        Assert.StartsWith("The copy of 1 of the 2 files is on this PC, in ", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". a.txt couldn't be read and is gone for good.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal((true, true), (_page.Result.ShowOnPc is not null, _page.Result.Restore is not null));
    });

    // Pulled out in the bytes of the copy a delete makes first: out, and no question about a file that can't be read.
    [Fact]
    public Task AStickPulledOutAsADeleteCopiesAsksNothingMore() => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt"]);
        _rig.Bay.TakenOutIn = (BayWire.CommandPathRead, 1);
        await _jobs.DeleteAsync();
        Assert.Single(_page.Asked);
        Assert.Equal((CardNewsKind.Error, "The USB stick isn't in the PS2 any more"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.StartsWith("Nothing was deleted.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(_rig.Get(Stick + "a.txt"));
        Assert.NotNull(_rig.Get(Stick + "b.txt"));
    });

    // Pulled out while closing's question stands: what is gone is told, and the rest is neither looked for nor lost.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AStickPulledOutWhileClosingAsksEndsTheDelete(bool closes) => RunAsync(async () =>
    {
        await OpenStickAsync();
        _files.Select(["a.txt", "b.txt", "c.txt"]);
        var asks = AsksAsTheFirstGoes();
        var job = _jobs.DeleteAsync();
        await asks;
        await Until(() => _page.Lines[^1].News is { Files.Done: 1 } news && news.Headline != FilesTexts.CopyingBeforeDelete);
        _rig.Bay.StickOut = true;
        if (closes)
        {
            await _jobs.StopAsync();
        }
        else
        {
            _jobs.GoOn();
        }

        await job;
        Assert.Equal(closes ? "Deleting stopped" : "The USB stick isn't in the PS2 any more", _page.Result!.News.Headline);
        Assert.StartsWith("1 of 3 items ", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Null(_rig.Get(Stick + "a.txt"));
        Assert.NotNull(_rig.Get(Stick + "c.txt"));
    });

    // Of a drop on another place than the one shown: that one stays, and once the stick or card is in again the .part is an unfinished copy of
    // Loadout's. It goes without a copy, but on a card, which can't be told from another.
    [Theory]
    [InlineData("USB stick in the PS2", Stick, "The USB stick")]
    [InlineData("Memory card 1", Card, "Memory card 1")]
    public Task ADropPulledOutInItsBytesKnowsWhatItLeft(string place, string root, string which) => RunAsync(async () =>
    {
        await OpenAsync("+OPL");
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 2);
        await _jobs.DropAsync(new DropInto(RowOf(place).Place!, string.Empty), [PcFile("big.dat", 3 * BayWire.FileChunkMaxBytes)]);
        Assert.Equal((CardNewsKind.Error, which + " isn't in the PS2 any more"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.StartsWith("Nothing was copied.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal("+OPL", _files.ShownRow!.Name);

        _rig.Bay.StickOut = false;
        _rig.TheCard.TakenOut = false;
        await OpenAsync(place);
        var part = _files.Pane.Rows.Single(row => row.Name == "big.dat.part");
        Assert.Equal((FileRowState.Unfinished, "Unfinished copy"), (part.State, part.Changed));
        _files.Select([part.Name]);
        await _jobs.DeleteAsync();
        Assert.Equal((CardNewsKind.Ok, root == Card), (_page.Result!.News.Kind, _page.Result.ShowOnPc is not null));
        Assert.Null(_rig.Get(root + "big.dat.part"));
    });

    // The same drop once more, on a card that has room for it only as the .part it left goes for it.
    [Fact]
    public Task ADropOnceMoreTakesTheRoomOfWhatItLeft() => RunAsync(async () =>
    {
        const int Free = 400 << 10;
        void Has(long free) => _rig.Bay.PlaceSpaces[Card] = new(8 << 20, free, 1024, true, 0);
        Has(Free);
        await OpenAsync("Memory card 1");
        var file = PcFile("big.bin", 3 * BayWire.FileChunkMaxBytes);
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 2);
        await _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [file]);
        Assert.Equal("Memory card 1 isn't in the PS2 any more", _page.Result!.News.Headline);

        _rig.TheCard.TakenOut = false;
        var left = _rig.Get(Card + "big.bin.part")!.Length;
        Assert.InRange(left, 40 << 10, 128 << 10);
        Has(Free - left);
        await OpenAsync("Memory card 1");
        await _jobs.DropAsync(new DropInto(Place.Card(0), string.Empty), [file]);
        Assert.Equal(CardNewsKind.Ok, _page.Result!.News.Kind);
        Assert.Equal(await File.ReadAllBytesAsync(file), _rig.Get(Card + "big.bin"));
        Assert.Null(_rig.Get(Card + "big.bin.part"));
    });

    // Pulled out as the file it replaces is read for its copy, which gives half of it and then no stick: it is no damaged file, and it stays.
    [Fact]
    public Task ADropPulledOutAsItReadsTheFileItReplacesLeavesIt() => RunAsync(async () =>
    {
        await OpenStickAsync();
        var old = _rig.Get(Stick + "APPS/BOOT.ELF");
        _rig.Bay.TakenOutIn = (BayWire.CommandPathRead, 1);
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("BOOT.ELF", 77)]);
        Assert.Single(_page.Asked);
        Assert.Equal((CardNewsKind.Error, "The USB stick isn't in the PS2 any more"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.StartsWith("Nothing was copied.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(old, _rig.Get(Stick + "APPS/BOOT.ELF"));
        Assert.Null(_rig.Get(Stick + "APPS/BOOT.ELF.part"));
    });

    // The older .bak must go for the file replaced to be kept as one: marked, it is named, and nothing changes.
    [Fact]
    public Task ADropOverAFileWhoseBakIsMarkedNamesTheBak() => RunAsync(async () =>
    {
        _rig.Set(Stick + "APPS/BOOT.ELF.bak", Made(35, 8));
        _rig.Bay.MarkedReadOnly.Add(Stick + "APPS/BOOT.ELF.bak");
        await OpenStickAsync();
        var old = _rig.Get(Stick + "APPS/BOOT.ELF");
        await _jobs.DropAsync(new DropInto(Place.Stick, "APPS"), [PcFile("BOOT.ELF", 77)]);
        Assert.Contains("BOOT.ELF.bak" + Marked, _page.Result!.News.Detail, StringComparison.Ordinal);
        Assert.NotEqual(CardNewsKind.Ok, _page.Result.News.Kind);
        Assert.Equal((old, 35), (_rig.Get(Stick + "APPS/BOOT.ELF"), _rig.Get(Stick + "APPS/BOOT.ELF.bak")!.Length));

        // Found before the first byte: a big file isn't sent for nothing.
        Assert.Empty(_rig.Bay.PathWrites);
        Assert.Null(_rig.Get(Stick + "APPS/BOOT.ELF.part"));
    });

    // ---- New folder ----

    // Enter makes it on a memory card too, and closing then waits for what no Cancel stops.
    [Fact]
    public Task ANewFolderOnACardIsMadeByEnterAndClosingWaitsForIt() => RunAsync(async () =>
    {
        await OpenAsync("Memory card 1");
        _page.Answers = _ => Typed("MINE");
        var waits = new List<string?>();
        _page.Shown = () => waits.Add(_jobs.ClosingWaits);
        await _jobs.NewFolderAsync();
        Assert.False(Assert.Single(_page.Asked).CancelIsDefault);
        Assert.Equal((CardNewsKind.Ok, "Loadout is making a folder on memory card 1. Close it once that is done."), (_page.Result!.News.Kind, waits[^1]));
        Assert.Null(_jobs.ClosingWaits);
    });

    // ---- Partitions, and the menus' items that start Loadout Bay ----

    // An item may name a copy of Loadout Bay in a partition that isn't there: once it is made, what the page read of the ways to start it is old.
    [Theory]
    [InlineData("Loadout Bay|hdd0:+LOADOUT27:pfs:/loadout-bay.elf", 1)]
    [InlineData("w|hdd0:+LOADOUT27:pfs:/w.elf", 0)]
    [InlineData("Loadout Bay|hdd0:+MEDIA:pfs:/loadout-bay.elf", 0)]
    public Task APartitionAnItemStartsLoadoutBayFromMakesTheReadOld(string item, int times) => RunAsync(async () =>
    {
        await OpenAsync("USB stick in the PS2", Context(Starting(item)));
        _page.Answers = _ => new FileAnswer(0, 0, "+LOADOUT27");
        await _jobs.MakePartitionAsync();
        Assert.True(IsOnDisk("+LOADOUT27"));
        Assert.Equal((CardNewsKind.Ok, 1, times, times), (_page.Result!.News.Kind, _page.DiskReads, _page.SetupReads, _page.AppReads));
    });
}
