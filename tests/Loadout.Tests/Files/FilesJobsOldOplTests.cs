using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Remove partition… on the partition OPL left, from a press on the Files tab to what is read again: the way of its own (<see cref="OldOplRemoval"/>).</summary>
public sealed class FilesJobsOldOplTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static readonly Place Old = new(PlaceKind.Partition, "+OPL");

    private readonly OplLookRig _rig = new();
    private readonly FilesPutRights _putRights;
    private readonly FilesBrowser _files;
    private readonly FilesJobs _jobs;
    private readonly Page _page;
    private readonly List<Exception> _unexpected = [];

    public FilesJobsOldOplTests()
    {
        Bay.WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"));
        var rig = Opl.Rig;
        _putRights = new FilesPutRights(rig.Turn, (_, ct) => rig.ConnectAsync(ct), rig.Records, rig.Copies, rig.Log);
        _files = new FilesBrowser(rig.Turn, (_, ct) => rig.ConnectAsync(ct), rig.Copies, _putRights, rig.Log, "0.12.0", clock: rig.Clock);
        _page = new Page(this);
        _jobs = new FilesJobs(
            _page, _files, rig.Turn, (_, ct) => rig.ConnectAsync(ct), rig.Copies, rig.Records, _putRights, files => rig.Recycle(files), _ => true, rig.Log, _unexpected.Add, rig.Clock)
        {
            Opl = Opl.Runner.Opl,
            OplChanged = (key, result) => _rig.Look.Ran(key, result),
        };
    }

    public void Dispose()
    {
        Assert.Empty(_unexpected);
        _files.Dispose();
        _rig.Dispose();
    }

    private OplRunRig Opl => _rig.Opl;

    private FakeLoadoutBay Bay => _rig.Bay;

    private bool IsThere => Bay.Partitions!.Exists(each => each.Name == "+OPL");

    // OPL moved a week ago and the PS2 started from the new partition since; then the press, with the tab as that read shows it.
    private async Task PressAsync(bool past = false, bool stopped = false, Action? before = null, Func<Task>? looks = null)
    {
        if (past)
        {
            Bay.Disk = new BayFreeSpace(300UL << 21, 0);
            Bay.Partitions!.Add(new("PP.SLUS-20312..GAME", 140 * 1024, FakePartitionKind.Game));
        }

        if (stopped)
        {
            Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("bay_started=849098096\n", string.Empty, StringComparison.Ordinal);
        }

        await Opl.MovedAsync();
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        await Opl.ReadAsync();
        Opl.Setup = _rig.Look.Judged(Opl.Setup!);
        before?.Invoke();
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(7));
        await (looks?.Invoke() ?? Task.CompletedTask);
        using var window = new OneThread();
        await window.Run(async () =>
        {
            _files.Show(true);
            _files.ShowRead(Opl.Context);
            for (var tries = 0; !_files.ShowsFolder || Opl.Rig.Turn.Holder is not null; tries++)
            {
                Assert.True(tries < 2000, "The tab didn't open.");
                await Task.Delay(5);
            }

            await _jobs.RemovePartitionAsync(Old);
        }).WaitAsync(Limit);
    }

    [Fact]
    public async Task ItAsksOnceAndEverythingIsReadAgain()
    {
        await PressAsync();

        var question = Assert.Single(_page.Asked);
        Assert.Equal("Remove OPL's old partition, +OPL?", question.Title);
        Assert.Equal((CardNewsKind.Ok, "OPL's old partition is removed"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.Equal((false, 1, 1, 1), (IsThere, _page.SetupReads, _page.AppReads, _page.DiskReads));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));

        // The rail names it, with its step.
        Assert.Contains(_page.Rail, line => line.StartsWith("OPL's old partition · 2 of 3", StringComparison.Ordinal));
        Assert.False(_page.AskedWhileConnected);
    }

    [Fact]
    public async Task ANoLeavesAllAsItIs()
    {
        _page.Answers = _ => null;

        await PressAsync();

        Assert.Equal((1, null, true, 0), (_page.Asked.Count, _page.Result, IsThere, _page.SetupReads));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
    }

    // Past 128 GiB the question about the start comes first; only its yes brings the second one.
    [Theory]
    [InlineData(FilesTexts.StartedAsThePs2Started, 2, false)]
    [InlineData(FilesTexts.StartNotSure, 1, true)]
    [InlineData(FilesTexts.StartedFromAProgram, 1, true)]
    [InlineData(null, 1, true)]
    public async Task HowThePs2WasStartedIsAskedFirst(string? answer, int questions, bool there)
    {
        _page.Answers = question => question.Choices.Count == 3 ? answer is null ? null : new FileAnswer(0, question.Choices.ToList().IndexOf(answer), string.Empty) : FileAnswer.Yes;

        await PressAsync(past: true);

        Assert.Equal((questions, there), (_page.Asked.Count, IsThere));
        Assert.Equal(FilesTexts.AskHowStarted, _page.Asked[0].Title);
        Assert.Equal(answer is null ? null : there ? "The old partition stays for now" : "OPL's old partition is removed", _page.Result?.News.Headline);
        Assert.False(_page.AskedWhileConnected);
    }

    // The offer in the bar can't come true after that answer, so it goes, and the news say how to find out; the next start is looked at again.
    [Theory]
    [InlineData(FilesTexts.StartNotSure, true)]
    [InlineData(null, false)]
    public async Task ThatOnesStartIsntKnownTakesTheOfferAway(string? answer, bool goes)
    {
        OplFinding? offer = null;
        _page.Answers = question => answer is null ? null : new FileAnswer(0, question.Choices.ToList().IndexOf(answer), string.Empty);

        await PressAsync(past: true, looks: async () =>
        {
            // The move's end, which this Loadout didn't see, is told first.
            await _rig.ConnectAsync();
            _rig.Look.Leave(_rig.Key);
            offer = _rig.Look.FindingOf(_rig.Key);
        });

        Assert.Equal(OplFindingAct.RemoveOld, offer?.Act);
        Assert.Equal(goes ? null : offer, _rig.Look.FindingOf(_rig.Key));
        Assert.True(IsThere);
    }

    // With a clock that tells no time the connection stays for that question alone, and is given back whatever the answer is.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithAStoppedClockTheConnectionIsGivenBack(bool yes)
    {
        _page.Answers = question => !yes ? null : question.Choices.Count == 3 ? new FileAnswer(0, 1, string.Empty) : FileAnswer.Yes;

        await PressAsync(past: true, stopped: true);

        Assert.Equal((yes ? 2 : 1, !yes), (_page.Asked.Count, IsThere));
        Assert.True(_page.AskedWhileConnected);

        // But for the tab's own reads afterwards.
        Assert.True(Opl.Rig.Turn.Holder is null or BayUse.Files);
    }

    // The read after it drops what another tab has unsaved of the menus it changes: the question says so.
    [Fact]
    public async Task UnsavedChangesOfAMenuItChangesAreToldOf()
    {
        await PressAsync(before: () => _page.Unsaved = new UnsavedSetup(null, [MenuSession.From(StartupMenus.Of(Opl.Setup!).Menus[0], Opl.Setup!).Remove(0)]));

        var kept = FilesTouched.Drops(Opl.Setup!, _page.Unsaved, [], new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Bay.PathFiles[FreeHdBootCnf] }) is null;
        Assert.Equal(!kept, Assert.Single(_page.Asked).Body.Contains("Your unsaved changes on the Start-up menu tab go too.", StringComparison.Ordinal));
        Assert.False(kept);
    }

    [Fact]
    public async Task OffIsSaidWithItsReason()
    {
        await PressAsync(before: () => Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText(OplRunRig.OplItem, OplRunRig.BayItem)));

        Assert.Empty(_page.Asked);
        Assert.Equal((CardNewsKind.Warn, "Nothing was removed"), (_page.Result!.News.Kind, _page.Result.News.Headline));
        Assert.StartsWith("The start-up menu still starts programs from this partition.", _page.Result.News.Detail, StringComparison.Ordinal);
        Assert.True(IsThere);
    }

    private sealed class Page(FilesJobsOldOplTests test) : IFilesPage
    {
        public List<FileQuestion> Asked { get; } = [];

        public Func<FileQuestion, FileAnswer?> Answers { get; set; } = _ => FileAnswer.Yes;

        public HashSet<string> Rail { get; } = [];

        public bool AskedWhileConnected { get; private set; }

        public FilesResult? Result { get; private set; }

        public int SetupReads { get; private set; }

        public int AppReads { get; private set; }

        public int DiskReads { get; private set; }

        public UnsavedSetup Unsaved { get; set; } = UnsavedSetup.None;

        public CancellationTokenSource? Begin()
        {
            test._files.Busy = true;
            return new CancellationTokenSource();
        }

        public void Shows(CardNews line, bool canStop) => Rail.Add(line.RailLine ?? string.Empty);

        public FileAnswer? Ask(FileQuestion question)
        {
            AskedWhileConnected |= test.Opl.Rig.Turn.Holder is not (null or BayUse.Files);
            Asked.Add(question);
            return Answers(question);
        }

        public Task<bool> ReadSetupAsync()
        {
            SetupReads++;
            return Task.FromResult(true);
        }

        public void CardsChanged()
        {
        }

        public void AppsChanged() => AppReads++;

        public void DiskChanged(ListedPs2 ps2) => DiskReads++;

        public void Install(IReadOnlyList<string> games)
        {
        }

        public void Ended(FilesResult? result, bool logged)
        {
            Result = result;
            test._files.Busy = false;
        }
    }
}
