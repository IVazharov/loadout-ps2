using Loadout.Bay;
using Loadout.Cards;
using Microsoft.Data.Sqlite;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>The bar of changes that were cut short (<see cref="FindsBar"/>), whose finds are shown, and what a find that is left says.</summary>
public sealed class FindsBarTests : IDisposable
{
    private const string Name = "BOOT.ELF";
    private const string Path = Disk + Name;

    private readonly PutRightRig _rig = new();
    private readonly byte[] _old = Made(5000, 1);
    private readonly byte[] _new = Made(7000, 2);

    public void Dispose() => _rig.Dispose();

    private static FilesFind Of(string path, CardNewsKind kind = CardNewsKind.Warn, int id = 1) =>
        new(PanesScene.Record(path, id: id), new CardNews(kind, "Headline " + id, "Detail."), null);

    private static FileQuestion Question { get; } = new("Q?", string.Empty, CardQuestionKind.Warn, true, "_Yes", "No");

    private static (FindAction, string)[] Buttons(FilesFind find) => [.. FindsBar.Of([find])!.Buttons.Select(button => (button.Action, button.Label))];

    // ---- The bar ----

    [Fact]
    public void OneFindShowsAtATimeAndCountsTheOthers()
    {
        var (one, two, three) = (Of(Path, id: 1), Of(Path + "2", id: 2), Of(Path + "3", id: 3));

        Assert.Null(FindsBar.Of([]));
        var bar = FindsBar.Of([one, two, three])!;
        Assert.Equal((one, one.News, "1 of 3"), (bar.Find, bar.News, bar.Count));
        Assert.Equal((two, "1 of 2"), FindsBar.Of([two, three]) is { } next ? (next.Find, next.Count) : default);
        Assert.Equal(string.Empty, FindsBar.Of([three])!.Count);
    }

    [Fact]
    public void EachFindHasTheButtonsItsAnswerNeeds()
    {
        var find = Of(Path);
        (FindAction, string) putBack = (FindAction.PutBack, "Put it back"), leave = (FindAction.Leave, "Leave it");

        Assert.Equal([(FindAction.Ok, "OK")], Buttons(find with { Closes = true }));
        Assert.Equal([putBack, leave], Buttons(find with { RestoresVersion = true }));
        Assert.Equal([putBack, leave], Buttons(find with { RestoresVersion = true, Question = Question }));
        Assert.Equal([putBack, leave], Buttons(find with { Restore = new FilesRestore("b", []) }));
        Assert.Equal([(FindAction.Check, "Check it"), leave], Buttons(find with { Check = TimeSpan.FromMinutes(2) }));
        Assert.Equal([(FindAction.AskThenLeave, "It's checked\u2026")], Buttons(find with { Pair = true, Question = Question }));
        Assert.Equal([leave], Buttons(find with { Pair = true }));
        Assert.Equal([(FindAction.AskThenLeave, "Stop asking\u2026")], Buttons(find with { Unsure = true, Question = Question }));

        // What may be another card's isn't closed without its question: the right card still finds it.
        Assert.Equal([putBack, (FindAction.NotNow, "Not now")], Buttons(find with { Unsure = true, Question = Question, RestoresVersion = true }));
        Assert.Equal([putBack, (FindAction.NotNow, "Not now")], Buttons(find with { Unsure = true, Question = Question, Restore = new FilesRestore("b", []) }));

        // What a check came to, with nothing left to do.
        Assert.Equal([(FindAction.Ok, "OK")], Buttons(find));
    }

    // ---- The line on the other pages ----

    [Fact]
    public void AnotherPageHasOneLineForWhatNeedsSomethingDone()
    {
        CardNews? Line(params FilesFind[] finds) => FindsBar.Line(finds);

        Assert.Null(Line());
        Assert.Null(Line(Of("mc0:/" + Name, CardNewsKind.Info)));
        Assert.Null(Line(Of("mc0:/" + Name) with { Unsure = true }));

        // One that has "Check it" waits for an answer too.
        Assert.Equal("BOOT.ELF on memory card 1.", Line(Of("mc0:/" + Name, CardNewsKind.Info) with { Check = TimeSpan.FromMinutes(1) })?.Detail);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "A change to the PS2's files didn't finish", "BOOT.ELF on memory card 1."), Line(Of("mc0:/" + Name)));
        Assert.Equal("CFG in +OPL, and 1 more.", Line(Of("mc0:/x", CardNewsKind.Info), Of(Disk + "APPS/CFG", id: 2), Of("mass0:/y", id: 3))!.Detail);
        Assert.Equal("Open Files", FilesTexts.OpenFiles);
    }

    // "Open Files" beside that line opens the folder it is about, the first one it names.
    [Fact]
    public void OpenFilesOpensWhereThatIs()
    {
        Assert.Null(FindsBar.At([]));
        Assert.Null(FindsBar.At([Of("mc0:/" + Name, CardNewsKind.Info), Of("mc0:/" + Name) with { Unsure = true }]));
        Assert.Equal(Disk + "APPS/CFG", FindsBar.At([Of("mc0:/x", CardNewsKind.Info), Of(Disk + "APPS/CFG", id: 2), Of("mass0:/y", id: 3)]));
    }

    // ---- Whose finds ----

    private FilesPutRights Look() => new(_rig.Rig.Turn, (_, ct) => _rig.Rig.ConnectAsync(ct), _rig.Rig.Records, _rig.Rig.Copies, _rig.Rig.Log);

    private static async Task RunAsync(Func<Task> test)
    {
        using var window = new OneThread();
        await window.Run(test).WaitAsync(Limit);
    }

    private void Lost()
    {
        _rig.Set(Path + ".bak", _old);
        _rig.Set(Path + ".part", _new);
        _rig.Cut(FilesChange.Replace, Path, _old, _new);
    }

    // Installed Games' Connect to a PS2 it can't tell has none; the Files tab still has those of the PS2 it shows.
    [Fact]
    public Task AConnectToAPs2NobodyKnowsShowsNoOthersFinds() => RunAsync(async () =>
    {
        Lost();
        var look = Look();
        await look.LookAsync("ps2", _rig.Key);
        var find = Assert.Single(look.Finds);
        var raised = 0;
        look.Found += (_, _) => raised++;

        await look.LookAsync("another", null);

        Assert.Empty(look.Finds);
        Assert.Equal(1, raised);
        Assert.Equal([find], look.FindsOf(_rig.Key));
        Assert.Empty(look.FindsOf("other"));
        Assert.Empty(look.FindsOf(null));

        await look.LookAsync("another", null);
        Assert.Equal(1, raised);
        await look.LookAsync("ps2", _rig.Key);
        Assert.Single(look.Finds);
    });

    // A check's outcome takes the find's place in the order; one that is whole by now is told, and goes with its OK.
    [Fact]
    public Task WhatACheckCameToTakesTheFindsPlace() => RunAsync(async () =>
    {
        Lost();
        var look = Look();
        await look.LookAsync("ps2", _rig.Key);
        var was = Assert.Single(look.Finds);
        var raised = 0;
        look.Found += (_, _) => raised++;
        var now = was with { News = new CardNews(CardNewsKind.Ok, "BOOT.ELF is whole", string.Empty), RestoresVersion = false };

        look.Replace(was, now);

        Assert.Equal([now], look.Finds);
        Assert.Equal(1, raised);
        look.Answered(now);
        Assert.Empty(look.Finds);
        look.Replace(was, now);
        Assert.Empty(look.Finds);
    });

    // ---- What a find that is left says ----

    private async Task<FilesFind> OneAsync() => Assert.Single(await _rig.FindAsync());

    [Theory]
    [InlineData(Disk, "Its earlier version should be BOOT.ELF.bak, beside it.")]
    [InlineData(Card, "Its earlier version is BOOT.ELF.bak, beside it.")]
    public async Task AFileLeftSaysThatItsEarlierVersionIsBesideIt(string root, string detail)
    {
        _rig.Set(root + Name + ".bak", _old);
        _rig.Set(root + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, root + Name, _old, _new);

        var result = await _rig.Runner.LeaveFindAsync(await OneAsync());

        Assert.Equal((CardNewsKind.Info, "BOOT.ELF is left as it is", detail), Said(result.News));
        Assert.True(result.ReadAgain);
        Assert.Empty(_rig.Open);
    }

    // Without a .bak the version before is this PC's copy.
    [Fact]
    public async Task AFileLeftWithoutItsBakSaysWhereThisPcHasIt()
    {
        _rig.Set(Path + ".part", _new);
        _rig.Cut(FilesChange.Replace, Path, _old, _new);
        var find = await OneAsync();
        Assert.True(find.RestoresVersion);

        var news = (await _rig.Runner.LeaveFindAsync(find)).News;

        Assert.StartsWith("Its earlier version is on this PC, in ", news.Detail, StringComparison.Ordinal);
        Assert.Contains("Replaced", news.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("in/deep/")]
    public async Task AFoldersDeleteLeftSaysWhereItsCopiesAre(string inside)
    {
        for (var i = 0; i < 3; i++)
        {
            _rig.Set(Disk + "CFG/" + inside + "f" + i, Made(40 + i, i));
        }

        _rig.Bay.CutAfterSteps(1);
        await _rig.DeleteAsync(Disk + "CFG");
        _rig.NoCut();
        var find = await OneAsync();
        Assert.NotNull(find.Restore);

        var news = (await _rig.Runner.LeaveFindAsync(find)).News;

        Assert.Equal((CardNewsKind.Info, "CFG is left as it is"), (news.Kind, news.Headline));
        Assert.StartsWith("The copies of its files are on this PC, in ", news.Detail, StringComparison.Ordinal);
        Assert.Contains("Deleted", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith("CFG.", news.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheYesToAQuestionSaysWhatItDid()
    {
        var pair = new FilesFind(PanesScene.Record("mass0:/a.elf", "mass0:/b.elf", FilesChange.Rename), new CardNews(CardNewsKind.Warn, "x", string.Empty), null) { Pair = true, Question = Question };
        const string Nothing = "Nothing was changed on the PS2.";

        Assert.Equal((CardNewsKind.Info, "Loadout lets you change a.elf and b.elf again", Nothing), Said((await _rig.Runner.LeaveFindAsync(pair)).News));
        Assert.Equal((CardNewsKind.Info, "a.elf is left as it is", string.Empty), Said((await _rig.Runner.LeaveFindAsync(pair with { Question = null })).News));
        var unsure = Of("mc0:/" + Name) with { Unsure = true, Question = Question };
        Assert.Equal((CardNewsKind.Info, "Loadout doesn't ask about BOOT.ELF any more", Nothing), Said((await _rig.Runner.LeaveFindAsync(unsure)).News));
        Assert.Equal((CardNewsKind.Info, "BOOT.ELF is left as it is", string.Empty), Said((await _rig.Runner.LeaveFindAsync(Of(Path) with { Check = TimeSpan.FromMinutes(2) })).News));
    }

    // One that couldn't be closed isn't said to be: it asks again.
    [Fact]
    public async Task AFindThatCantBeClosedSaysSo()
    {
        Lost();
        var find = await OneAsync();
        var runner = _rig.Runner;
        using (var store = new SqliteConnection("Data Source=" + _rig.Rig.Store.DatabasePath + ";Pooling=False"))
        {
            store.Open();
            using var drop = store.CreateCommand();
            drop.CommandText = "DROP TABLE files_changes;";
            drop.ExecuteNonQuery();
        }

        var news = (await runner.LeaveFindAsync(find)).News;

        Assert.Equal((CardNewsKind.Warn, "Loadout couldn't note that", "It asks again at the next Connect."), Said(news));
    }
}
