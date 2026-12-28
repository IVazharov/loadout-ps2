using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Files.PartitionRig;

namespace Loadout.Files;

// The rarer cases.
public sealed partial class PartitionRemovalTests
{
    private const string HeaderItem = "Free HDBoot's menu item Header starts its program from +OPL2, so it stops working.";
    private const string HeaderGone = " The program in +OPL2's own header can't be copied to this PC: it's gone for good.";

    // ---- I1: the program in the partition's own header ----

    private void HasHeader(string value = "hdd0:+opl2:patinfo")
    {
        Uses(("Header", [value]));
        StartedFrom("mc0:/BOOT/loadout-bay.elf");
    }

    private void StartedFrom(string? path) => _rig.Setup = OnThePs2(_rig.Setup with { Info = _rig.Setup.Info with { BayPath = path } });

    [Theory]
    [InlineData("hdd0:+OPL2:PATINFO")]
    [InlineData("$RUNKELF:hdd0:+opl2:patinfo")]
    public async Task TheProgramInItsHeaderIsGoneForGoodAndToldSo(string value)
    {
        _rig.Scene();
        HasHeader(value);
        var plan = await _rig.AskedAsync();
        Assert.Equal("Remove +OPL2 and its 3 files?", plan.Question!.Title);
        Assert.Equal("This deletes everything in the partition +OPL2 from the PS2: 3 files, 64 KB." + HeaderGone + LeaveOn, plan.Question.Body);
        Assert.Equal(plan.Question.Body, plan.Question.Show!(new FileAnswer(0, 1, string.Empty)).Body);
        Assert.Equal([HeaderItem], plan.Question.Items);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.StartsWith("The program in its own header is gone. " + RoomNow + " Its files are on this PC, in " + InNews(result) + ".", result.News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneWithAProgramInItsHeaderIsNeverEmpty(bool folder)
    {
        if (folder)
        {
            _rig.Rig.Folder(Root + "/APPS");
        }

        HasHeader();
        var plan = await _rig.AskedAsync();
        Assert.Equal(
            ("Remove +OPL2 for good?", "The partition +OPL2 is deleted from the PS2, and its 2 GB become free." + HeaderGone + LeaveOn, "_Remove for good"),
            (plan.Question!.Title, plan.Question.Body, plan.Question.Confirm));
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal("The hard disk has room for a new partition of up to 8 GB.", result.News.Detail);
    }

    [Fact]
    public async Task TheHeaderOfOneThatCantBeOpenedIsToldToo()
    {
        _rig.Opens(Name, opens: false);
        HasHeader();
        Assert.EndsWith(" Its 2 GB become free." + HeaderGone + LeaveOn, (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("hdd0:+OPL2:pfs:/APPS/x.elf")]
    [InlineData("hdd0:+OPL22:PATINFO")]
    [InlineData("hdd0:+OPL2:pfs:/PATINFO")]
    public async Task AnyOtherItemSaysNothingOfAHeader(string value)
    {
        HasHeader(value);
        var question = (await _rig.AskedAsync()).Question!;
        Assert.Equal("Remove the empty partition +OPL2?", question.Title);
        Assert.DoesNotContain("header", question.Body, StringComparison.Ordinal);
    }

    // ---- M4: Loadout Bay may have been started from a header ----

    [Fact]
    public async Task AHeaderProgramStaysWhileNobodyKnowsWhereLoadoutBayStarted()
    {
        HasHeader();
        StartedFrom(null);
        const string Kept = "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it. "
            + "Start Loadout Bay from the PS2's menu, then connect.";
        Assert.Equal(Kept, PartitionRemoval.Off(Part(Name), _rig.Setup));
        Assert.Null(PartitionRemoval.Off(Part("+MEDIA"), _rig.Setup));
        Assert.Equal(Kept, (await _rig.PlanAsync()).Off);
        Uses(("File", ["hdd0:+OPL2:pfs:/x.elf"]));
        Assert.Null(PartitionRemoval.Off(Part(Name), _rig.Setup));
    }

    // ---- M1: after a disk error whose look tells nothing ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemoveNobodyCouldLookAtAfterItsErrorIsNotKnown(bool gone)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        _rig.Bay.HangUpOn = (BayWire.CommandPartRepair, 1);
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair && gone)
            {
                _rig.Bay.Partitions!.RemoveAll(each => each.Name == Name);
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Warn, "Loadout doesn't know whether +OPL2 was removed"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith(
            "The hard disk gave an error, and Loadout couldn't look at it after that. Connect again to see what's there. The copies of its files are on this PC, in ",
            result.News.Detail,
            StringComparison.Ordinal);
        Assert.Equal(3, _rig.OnPc().Length);
    }

    // ---- What no test told apart ----

    [Fact]
    public async Task AFileOfTheSameSizeWithAnotherDateIsAnotherFile()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.PathDates[Root + "/readme.txt"] = _rig.Bay.PathClock.AddMinutes(2);
        Assert.Equal("+OPL2 changed since Loadout counted it", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // The disk tells the two apart, so what is looked at is the one of exactly that name.
    [Fact]
    public async Task ANameInAnotherCaseIsAnotherPartition()
    {
        _rig.Bay.Partitions!.Insert(4, new("+opl2", 512));
        var plan = await _rig.AskedAsync();
        Assert.Contains("and its 2 GB become free.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal("+OPL2 is removed", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
        Assert.True(_rig.IsListed("+opl2"));
        Assert.False(_rig.IsListed());
        Assert.Equal("+OPL2 isn't on the hard disk any more", (await _rig.PlanAsync()).Refusal!.News.Headline);
    }

    [Fact]
    public async Task AnotherPs2BetweenTheCopyAndTheRemoveLosesNothing()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            // The copy's own look is over by the time its second connection asks which PS2 this is.
            lists += command == BayWire.CommandPartList ? 1 : 0;
            if (lists == 1 && command == BayWire.CommandConsoleInfo)
            {
                _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            }
        };
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Equal(1, lists);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // As many files and folders, but not as many bytes, or a name less that can't be used.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACountOfOtherBytesOrNamesGivesNoQuestion(bool bytes)
    {
        _rig.Scene();
        if (!bytes)
        {
            _rig.Bay.PathFiles[Bad("APPS")] = [1];
        }

        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathTree && bytes)
            {
                _rig.Bay.PathFiles[Root + "/readme.txt"] = new byte[31];
            }
            else if (command == BayWire.CommandPathTree)
            {
                _rig.Bay.PathFiles.Remove(Bad("APPS"));
            }
        };
        Assert.Equal("+OPL2 changed since Loadout counted it", (await _rig.PlanAsync()).Refusal!.News.Headline);
    }

    // ---- A folder the disk's own error keeps from being listed ----

    private const string Rest = "Nothing is copied to this PC first, not even what can be read: everything in the partition is gone for good.";
    private const string KeepFirst = " To keep what still opens, cancel, and use Copy to this PC… first.";

    [Fact]
    public async Task AFolderThatCantBeListedIsAskedAbout()
    {
        _rig.Scene();
        Uses(("w", ["hdd0:+OPL2:pfs:/APPS/x.elf"]));
        _rig.Unlisted("APPS/sub");
        var plan = await _rig.AskedAsync();
        var question = plan.Question!;
        Assert.Equal(
            ("Remove +OPL2 without knowing what's in it?", "_Remove for good", true, true, CardQuestionKind.Warn),
            (question.Title, question.Confirm, question.CancelIsDefault, question.Destructive, question.Kind));
        Assert.Equal(
            "The PS2's hard disk gives an error at the folder APPS/sub in +OPL2, so Loadout can't tell what's in there: OPL's memory cards may be, too. "
                + "Loadout can see at least 2 files (64 KB). " + Rest + KeepFirst + " Its 2 GB become free." + LeaveOn,
            question.Body);
        Assert.Equal(["Free HDBoot's menu item w starts its program from +OPL2, so it stops working."], question.Items);
        Assert.Empty(question.Choices);
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Null(plan.PcFolder);

        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The hard disk has room for a new partition of up to 8 GB."), Said(result));
        Assert.Empty(_rig.OnPc());
    }

    [Fact]
    public async Task WhatIsKnownOfItIsToldWhateverItIs()
    {
        _rig.Scene();
        _rig.Rig.PutSize(Root + "/Movies/film.mkv", 5 * Gb);
        _rig.Rig.Folder(Root + "/bad");
        _rig.Bay.PathFiles[Bad("Movies")] = [1];
        HasHeader();
        _rig.Unlisted("APPS/sub", "empty", "bad");
        Assert.Equal(
            "The PS2's hard disk gives an error at the folder bad and 2 more in +OPL2, so Loadout can't tell what's in there: OPL's memory cards may be, too. "
                + "Loadout can see at least 3 files (4 GB) and 1 item with a name or path it can't use, which may be a folder with OPL's memory cards. " + Rest + HeaderGone + KeepFirst + " Its 2 GB become free." + LeaveOn,
            (await _rig.AskedAsync()).Question!.Body);
    }

    [Fact]
    public async Task WithTheTopFolderUnreadNothingIsKnown()
    {
        _rig.Scene();
        _rig.Unlisted(string.Empty);
        Assert.Equal(
            "The PS2's hard disk gives an error at the top folder of +OPL2, so Loadout can't tell what's in there: OPL's memory cards may be, too. "
                + Rest + " Its 2 GB become free." + LeaveOn,
            (await _rig.AskedAsync()).Question!.Body);
    }

    // Only what Loadout can't copy is there to see: Copy to this PC… would save nothing.
    [Fact]
    public async Task WhereNothingCanBeSavedNoCopyIsNamed()
    {
        _rig.Rig.PutSize(Root + "/film.mkv", 5 * Gb);
        _rig.Rig.Folder(Root + "/bad");
        _rig.Unlisted("bad");
        var body = (await _rig.AskedAsync()).Question!.Body;
        Assert.Contains("at least 1 file (4 GB). ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy to this PC", body, StringComparison.Ordinal);
    }

    // What Loadout Bay keeps, and the last way to start it, come first.
    [Fact]
    public async Task WhatKeepsItComesBeforeWhatCantBeRead()
    {
        _rig.Scene();
        _rig.Unlisted("APPS");
        Uses(("Loadout Bay", ["hdd0:+OPL2:pfs:/BAY/loadout-bay.elf"]));
        StartedFrom("hdd0:+OPL2/BAY/loadout-bay.elf");
        Assert.StartsWith("Loadout Bay could no longer be started", (await _rig.PlanAsync()).Off, StringComparison.Ordinal);
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
        Assert.Equal("No.", (await _rig.PlanAsync()).Off);
    }

    // The first look's connection, on which the last way to start Loadout Bay asks too, and two more for a folder that fails, on its own one too;
    // then the second look's.
    private const int SecondLook = 5;

    // The connections so far, by the setup each asks for first; from the one given on, what fails and is there is changed.
    private int _connections;

    private void OnConnection(int nth, Action then)
    {
        _rig.Bay.Commands.Clear();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo && ++_connections == nth)
            {
                then();
            }
        };
    }

    // The error must come again, on another connection: a listing that works there gives the question of any other partition.
    [Fact]
    public async Task AnErrorThatDoesntComeAgainIsForgotten()
    {
        _rig.Scene();
        _rig.Unlisted("APPS");
        OnConnection(2, _rig.Listed);
        var plan = await _rig.AskedAsync();
        Assert.Equal("Remove +OPL2 and its 3 files?", plan.Question!.Title);
        Assert.Equal(2, _connections);
        Assert.Equal(2, plan.Answers.Count);
    }

    // What the first look saw is never forgotten: a partition that doesn't open the second time isn't one nobody could look into.
    [Theory]
    [InlineData("VMC/a.bin")]
    [InlineData("VMC/")]
    [InlineData("other/a.bin")]
    public async Task OneThatStopsOpeningAfterTheFirstLookGivesNoQuestion(string there)
    {
        _rig.Scene();
        if (there.EndsWith('/'))
        {
            _rig.Rig.Folder(Root + "/" + there.TrimEnd('/'));
        }
        else
        {
            _rig.Rig.Put(Root + "/" + there, 40);
        }

        _rig.Unlisted("APPS/sub");
        OnConnection(SecondLook, () => _rig.Opens(PartitionRig.Name, opens: false));
        var plan = await _rig.PlanAsync();
        Assert.Null(plan.Question);
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't count what's in +OPL2"), (plan.Refusal!.News.Kind, plan.Refusal.News.Headline));
        Assert.EndsWith("Nothing was removed.", plan.Refusal.News.Detail, StringComparison.Ordinal);
        Assert.True(plan.Refusal.ReadAgain);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // Loadout Bay's own no that comes only after the question holds for a partition with an unread folder too.
    [Fact]
    public async Task ANoOfLoadoutBaysAfterTheQuestionKeepsIt()
    {
        _rig.Scene();
        _rig.Unlisted("APPS/sub");
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "A launcher reads its settings from this partition.");
        _rig.Bay.Commands.Clear();
        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal("Loadout Bay keeps +OPL2", result.News.Headline);
        Assert.StartsWith("A launcher reads its settings from this partition.", result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(BayWire.CommandPartRemove, _rig.Bay.Commands);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // Another folder the second time, or anything else that differs, is no answer yet.
    [Theory]
    [InlineData("other folder")]
    [InlineData("one more")]
    [InlineData("new file")]
    [InlineData("hidden")]
    public async Task ASecondLookThatDiffersGivesNoQuestion(string what)
    {
        _rig.Scene();
        _rig.Unlisted("APPS/sub");
        OnConnection(SecondLook, () => Differs(what));
        var plan = await _rig.PlanAsync();
        Assert.Null(plan.Question);
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't count what's in +OPL2"), (plan.Refusal!.News.Kind, plan.Refusal.News.Headline));
        Assert.EndsWith("Nothing was removed.", plan.Refusal.News.Detail, StringComparison.Ordinal);
        Assert.Same(plan.Refusal, await _rig.RemoveAsync(plan with { Answers = [DeleteWay.WithoutCopy] }, DeleteWay.WithoutCopy));
    }

    private void Differs(string what)
    {
        switch (what)
        {
            case "reads now":
                _rig.Listed();
                break;
            case "other folder":
                _rig.Unlisted("empty");
                break;
            case "one more":
                _rig.Unlisted("APPS/sub", "empty");
                break;
            case "new file":
                _rig.Bay.PathFiles[Root + "/new"] = [1];
                break;
            case "cards":
                _rig.Rig.Put(Root + "/VMC/a.bin", 40);
                break;
            default:
                Change(what);
                break;
        }
    }

    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusNotFound)]
    public async Task OnlyTheDisksOwnErrorIsOffered(int status)
    {
        _rig.Scene();
        foreach (var counts in new[] { false, true })
        {
            _rig.Unlisted(["APPS"], status, counts);
            var plan = await _rig.PlanAsync();
            Assert.Equal((null, null, "Loadout couldn't count what's in +OPL2"), (plan.Question, plan.Off, plan.Refusal!.News.Headline));
        }
    }

    // PFS answers so for a folder whose entry or block list points outside the partition: it can't be listed, and never keeps the partition.
    [Theory]
    [InlineData(BayWire.StatusNoAddress)]
    [InlineData(BayWire.StatusInvalid)]
    public async Task ADamagedFolderIsOneThatCantBeListed(int status)
    {
        _rig.Scene();
        _rig.Unlisted(["APPS"], status);
        var plan = await _rig.AskedAsync();
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Contains("at the folder APPS in +OPL2", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Kind);
        Assert.False(_rig.IsListed());
    }

    // One that lists on a fresh mount was only blamed for another's error.
    [Theory]
    [InlineData(BayWire.StatusNoAddress)]
    [InlineData(BayWire.StatusInvalid)]
    public async Task ADamagedFolderMakesNoOtherLookDamaged(int status)
    {
        _rig.Scene();
        _rig.Rig.Put(PartitionRig.Root + "/VMC/a.bin", 70_000, 4);
        _rig.Unlisted(["empty"], status);
        var plan = await _rig.AskedAsync();
        Assert.Equal(["empty"], plan.Look!.Unread);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Contains("VMC/a.bin", string.Join('|', _rig.OnPc()).Replace('\\', '/'), StringComparison.Ordinal);
    }

    // Each folder lists and yet the count fails: no folder can be named, so nothing is offered.
    [Fact]
    public async Task ACountThatFailsAloneGivesNoQuestion()
    {
        _rig.Scene();
        _rig.Unlisted([], BayWire.StatusIo);
        Assert.Equal("Loadout couldn't count what's in +OPL2", (await _rig.PlanAsync()).Refusal!.News.Headline);
    }

    // A PS2 that is busy, or gave up on the count, tells nothing of the folder, whatever its listing says.
    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusNotFound)]
    public async Task ACountThatFailsOtherwiseGivesNoQuestion(int status)
    {
        _rig.Scene();
        _rig.Bay.PathTreeStatus = _ => status;
        Assert.Equal("Loadout couldn't count what's in +OPL2", (await _rig.PlanAsync()).Refusal?.News.Headline);
    }

    [Fact]
    public async Task AListingThatFailsAloneIsAskedAbout()
    {
        _rig.Scene();
        _rig.Unlisted(["APPS"], BayWire.StatusIo, counts: true);
        Assert.Contains("at the folder APPS in +OPL2", (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public async Task ALostConnectionInEitherLookGivesNoQuestion(int nth)
    {
        _rig.Scene();
        _rig.Unlisted("APPS");
        _rig.Bay.Commands.Clear();
        _rig.Bay.HangUpOn = (BayWire.CommandPathBrowse, nth);
        var plan = await _rig.PlanAsync();
        Assert.Null(plan.Question);
        Assert.Contains("Nothing was removed.", plan.Refusal!.News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, SecondLook)]
    [InlineData(true, SecondLook)]
    public async Task AnotherPs2OrACancelBeforeTheSecondLookGivesNoQuestion(bool cancel, int nth)
    {
        _rig.Scene();
        _rig.Unlisted("APPS");
        using var stop = new CancellationTokenSource();
        OnConnection(nth, () =>
        {
            if (cancel)
            {
                stop.Cancel();
            }
            else
            {
                _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            }
        });
        var plan = await _rig.PlanAsync(ct: stop.Token);
        Assert.Null(plan.Question);
        Assert.Equal(cancel ? "Nothing was removed" : Ps2Texts.AnswersAt(_rig.Setup.Host), plan.Refusal!.News.Headline);
    }

    // Right before the remove the same folder must fail again, with all else as it was.
    [Theory]
    [InlineData("reads now")]
    [InlineData("other folder")]
    [InlineData("one more")]
    [InlineData("new file")]
    [InlineData("bigger")]
    [InlineData("hidden")]
    [InlineData("pieces")]
    [InlineData("cards")]
    public async Task WhatDiffersRightBeforeTheRemoveKeepsIt(string what)
    {
        _rig.Scene();
        _rig.Unlisted("APPS/sub");
        var plan = await _rig.AskedAsync();
        Differs(what);
        Assert.Equal(
            (CardNewsKind.Warn, "+OPL2 changed since Loadout counted it", "Nothing was removed. Try again."), Said(await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // Empty folders, so that all that could be listed is the same: only which of them failed tells the looks apart.
    [Theory]
    [InlineData("b")]
    [InlineData("a", "b")]
    public async Task OnlyTheVerySameFoldersCount(params string[] now)
    {
        _rig.Rig.Folder(Root + "/a");
        _rig.Rig.Folder(Root + "/b");
        _rig.Unlisted("a");
        var plan = await _rig.AskedAsync();
        _rig.Unlisted(now);
        Assert.Equal("+OPL2 changed since Loadout counted it", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
        _rig.Unlisted("a");
        OnConnection(SecondLook, () => _rig.Unlisted(now));
        Assert.Equal("Loadout couldn't count what's in +OPL2", (await _rig.PlanAsync()).Refusal?.News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // A yes to a partition that was read whole is none to one with a folder that fails since.
    [Theory]
    [InlineData(DeleteWay.CopyFirst)]
    [InlineData(DeleteWay.WithoutCopy)]
    public async Task AFolderThatFailsOnlySinceTheQuestionKeepsIt(DeleteWay way)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Unlisted("APPS");
        var result = await _rig.RemoveAsync(plan, way);
        Assert.Equal(CardNewsKind.Error, result.News.Kind);
        Assert.Contains("Nothing was removed", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    public static TheoryData<int> UnreadSeeds() => [.. Enumerable.Range(2400, 120)];

    /// <summary>
    /// A folder that fails, and something that changes or goes wrong at a random command of the plan or the remove: whatever is asked
    /// for tells, as the remove is sent, the files that can be seen by then, and none of them is a memory card's.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnreadSeeds))]
    public async Task WhatCantBeReadNeverGoesUntold(int seed)
    {
        var random = new Random(seed);
        string[] folders = ["", "A/", "A/B/", "C/", random.Next(4) == 0 ? "A/VMC/" : "D/"];
        for (var i = 0; i < 6; i++)
        {
            _rig.Rig.Put(Root + "/" + folders[random.Next(folders.Length)] + "f" + i + ".bin", random.Next(5_000), i);
        }

        _rig.Rig.Folder(Root + "/A/B");
        _rig.Rig.Folder(Root + "/C");
        var bad = new[] { "A", "A/B", "C" }[random.Next(3)];
        _rig.Unlisted(bad);
        var (at, what, count, reads) = (random.Next(1, 30), random.Next(7), 0, false);
        string[]? seen = null;
        using var stop = new CancellationTokenSource();

        string[] Seen() => [.. _rig.Bay.PathFiles.Keys.Where(path => path.StartsWith(Root + "/", StringComparison.Ordinal))
            .Where(path => reads || !path.StartsWith(Root + "/" + bad + "/", StringComparison.Ordinal))];

        _rig.Bay.Commands.Clear();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                seen = Seen();
            }

            if (++count != at)
            {
                return;
            }

            switch (what)
            {
                case 1:
                    stop.Cancel();
                    break;
                case 2:
                    _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command));
                    break;
                case 3:
                    _rig.Listed();
                    reads = true;
                    break;
                case 4:
                    _rig.Bay.PathFiles[Root + "/came"] = [9];
                    break;
                case 5:
                    _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
                    break;
                case 6:
                    _rig.Opens(PartitionRig.Name, opens: false);
                    break;
            }
        };

        var plan = await _rig.PlanAsync(ct: stop.Token);
        Assert.Null(seen);
        var looked = _rig.Bay.Commands.Contains(BayWire.CommandPathTree);
        if (plan.Question is not { } question)
        {
            Assert.NotNull(plan.Off ?? plan.Refusal?.News.Headline);
            return;
        }

        var result = await _rig.RemoveAsync(plan, plan.Answers[^1], stop.Token);
        if (seen is null)
        {
            Assert.True(_rig.IsListed());
            Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
            return;
        }

        if (question.Body.StartsWith("Loadout can't open it", StringComparison.Ordinal))
        {
            // Asked only of one that no look of this press had seen into.
            Assert.False(looked);
            return;
        }

        var files = seen.Length + (seen.Length == 1 ? " file" : " files");
        Assert.True(seen.Length == 0 || question.Body.Contains(files, StringComparison.Ordinal), files + ": " + question.Body);
        if (question.Title.EndsWith("without knowing what's in it?", StringComparison.Ordinal))
        {
            Assert.DoesNotContain(seen, path => path.Contains("/VMC/", StringComparison.Ordinal));
        }
    }
}
