using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Files.PartitionRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Make partition… (<see cref="PartitionMaking"/>, <see cref="FilesRunner.MakePartitionAsync"/>) and the repair of the disk's list.</summary>
public sealed class PartitionMakingTests : IDisposable
{
    private const long Gb = 1L << 30;
    private const string Limited = " On this PS2, new partitions stay in the first 128 GB of the hard disk, the part Sony's HDD Browser can read.";
    private const string UpTo8 = " Loadout makes partitions of up to 8 GB on this hard disk: bigger ones are made of pieces, which some PS2 disk tools damage.";

    private readonly PartitionRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static BayPartitions Disk(int[] fits, long free = 412 * Gb, long limit = 0, bool jail = false, int most = 8192, params string[] names) =>
        new(465 * Gb, free, limit, jail, most, fits, 3, [.. names.Select(name => new BayPartition(name, true, 128, 1, true, true, string.Empty))]);

    // ---- Whether one can be made ----

    [Theory]
    [InlineData(new[] { 128 }, 0, false, null)]
    [InlineData(new int[0], 0, false, "The hard disk has no room for a new partition.")]
    [InlineData(new int[0], 128, false, "The hard disk has no room for a new partition in its first 128 GB, the part Sony's HDD Browser can read.")]
    [InlineData(new int[0], 500, false, "The hard disk has no room for a new partition.")]
    [InlineData(new int[0], 128, true, "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.")]
    [InlineData(new[] { 128 }, 0, true, "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.")]
    public void ItIsOffWhereNoneCanBeMade(int[] fits, long limit, bool jail, string? off) =>
        Assert.Equal(off, PartitionMaking.Off(Disk(fits, limit: limit * Gb, jail: jail), Snapshot()));

    [Fact]
    public void ThereIsNoQuestionWhereItIsOff() => Assert.Throws<InvalidOperationException>(() => PartitionMaking.Ask(Disk([]), Snapshot()));

    // ---- The question ----

    [Fact]
    public void TheQuestionSaysFirstThatNobodyNeedsOne()
    {
        var question = PartitionMaking.Ask(Disk([128, 256, 512, 1024, 2048, 4096, 8192]), Snapshot());

        Assert.Equal(
            ("Make a partition", CardQuestionKind.Question, false, "_Make partition", "Cancel"),
            (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.StartsWith("You don't need one for games or for OPL. ", question.Body, StringComparison.Ordinal);
        Assert.EndsWith(" Leave the PS2 on until it's done.", question.Body, StringComparison.Ordinal);
        Assert.Equal(["128 MB", "256 MB", "512 MB", "1 GB", "2 GB", "4 GB", "8 GB"], question.Picker!.Options);
        Assert.Equal(("Size", 3), (question.Picker.Label, question.Picker.Selected));
        Assert.All(question.Picker.Enabled, Assert.True);
        Assert.Equal(("Name", "+FILES", 32, null), (question.Text!.Label, question.Text.Initial, question.Text.MaxLength, question.Text.Selected));
        Assert.Equal("412 GB of the hard disk is free." + UpTo8, question.Note);
    }

    [Theory]
    [InlineData(new[] { 128, 256, 512 }, 1, 0, "1 GB of the hard disk is free. The largest partition that fits is 512 MB.", 2)]
    [InlineData(new[] { 128, 256, 512, 1024 }, 1, 0, "1 GB of the hard disk is free.", 3)]
    [InlineData(new[] { 128, 256, 512, 1024, 2048, 4096, 8192 }, 48, 128, "48 GB of the hard disk is free for new partitions." + UpTo8 + Limited, 3)]
    [InlineData(new[] { 128 }, 48, 500, "48 GB of the hard disk is free. The largest partition that fits is 128 MB.", 0)]
    public void TheNoteSaysWhatIsFreeAndWhyTheSizesStop(int[] fits, long free, long limit, string note, int selected)
    {
        var question = PartitionMaking.Ask(Disk(fits, free * Gb, limit * Gb), Snapshot());
        Assert.Equal((note, selected), (question.Note, question.Picker!.Selected));
    }

    // A limit that isn't Sony's 128 GB, or that Loadout Bay said isn't, is the PS2's part.
    [Theory]
    [InlineData(100, null, "the PS2's part of the hard disk")]
    [InlineData(128, false, "the PS2's part of the hard disk")]
    [InlineData(128, true, "the first 128 GB of the hard disk, the part Sony's HDD Browser can read")]
    public void WhoseLimitItIsComesFromTheSetup(long limit, bool? sony, string part)
    {
        var setup = Snapshot();
        setup = sony is null ? setup : setup with { Info = setup.Info with { Limit = new BayDiskLimit((ulong)(limit * Gb / 512), sony.Value, false) } };
        Assert.EndsWith(" On this PS2, new partitions stay in " + part + ".", PartitionMaking.Ask(Disk([128], 48 * Gb, limit * Gb), setup).Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("+FILES", "+FILES2")]
    [InlineData("+files,+FILES2", "+FILES3")]
    [InlineData("+FILES2", "+FILES")]
    public void TheNameStartsAsOneTheDiskHasnt(string there, string starts) =>
        Assert.Equal(starts, PartitionMaking.Ask(Disk([128], names: there.Split(',')), Snapshot()).Text!.Initial);

    [Theory]
    [InlineData("+DATA", "PS2 programs find it as hdd0:+DATA.", true)]
    [InlineData("a", "PS2 programs find it as hdd0:a.", true)]
    [InlineData("_x", "PS2 programs find it as hdd0:_x.", true)]
    [InlineData("12345678901234567890123456789012", "PS2 programs find it as hdd0:12345678901234567890123456789012.", true)]
    [InlineData("123456789012345678901234567890123", "A partition's name has up to 32 letters, digits and + _ . -", false)]
    [InlineData("", "", false)]
    [InlineData("__x", "Names that start with __ are the PS2's own partitions.", false)]
    [InlineData("PP.x", "Names that start with PP. are games' partitions.", false)]
    [InlineData("pp.x", "Names that start with PP. are games' partitions.", false)]
    [InlineData("loadout.speedtest", "Loadout uses this name for its own test of the hard disk.", false)]
    [InlineData("+x.", "A name can't end with a dot.", false)]
    [InlineData("+MEDIA", "The hard disk has a partition named +Media already.", false)]
    [InlineData("a b", "A partition's name has up to 32 letters, digits and + _ . -", false)]
    [InlineData("a,b", "A partition's name has up to 32 letters, digits and + _ . -", false)]
    [InlineData("é", "A partition's name has up to 32 letters, digits and + _ . -", false)]
    public void ANameIsCheckedByLoadoutBaysRules(string name, string note, bool ok)
    {
        var text = PartitionMaking.Ask(Disk([128], names: "+Media"), Snapshot()).Text!;
        Assert.Equal((note, !ok && name.Length > 0, ok), text.Check(name));
    }

    // Every name the question takes, the fake takes by Loadout Bay's rules, and no other.
    [Fact]
    public async Task WhatTheQuestionTakesLoadoutBayTakes()
    {
        const string Of = "+_.-aPp1";
        var random = new Random(16);
        var disk = _rig.Disk();
        using var bay = await _rig.Rig.ConnectAsync();
        for (var i = 0; i < 400; i++)
        {
            var name = string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => Of[random.Next(Of.Length)]));
            var ok = PartitionMaking.Check(disk, name).Ok;
            try
            {
                await bay.MakePartitionAsync(name, 128, confirmed: false);
            }
            catch (LoadoutBayException ex)
            {
                Assert.True(ok == (ex.Status == BayWire.StatusCancelled), name);
            }
        }
    }

    [Theory]
    [InlineData('é', false)]
    [InlineData(' ', false)]
    [InlineData('/', false)]
    [InlineData('+', true)]
    [InlineData('Z', true)]
    public void TheBoxTakesOnlyWhatAPartitionsNameHas(char c, bool taken) => Assert.Equal(taken, PartitionMaking.Ask(Disk([128]), Snapshot()).Text!.Takes(c));

    // ---- Making it ----

    [Fact]
    public async Task AMadePartitionIsOpenedNext()
    {
        var result = await _rig.MakeAsync(_rig.Disk(), "+FILES", 1024);

        Assert.Equal((CardNewsKind.Ok, "+FILES is on the hard disk", "1 GB, ready for files. PS2 programs find it as hdd0:+FILES."), Said(result));
        Assert.Equal((new Place(PlaceKind.Partition, "+FILES"), true, true), (result.Opens, result.ReadAgain, result.DiskChanged));
        Assert.Equal([(1U, 1024, "+FILES")], _rig.Bay.PartitionsMade);
        var busy = Assert.Single(_rig.Told);
        Assert.Equal(("Making the partition +FILES", "Leave the PS2 on until it's done.", "Making a partition"), (busy.Headline, busy.Detail, busy.RailLine));
    }

    [Theory]
    [InlineData("__x", 0)]
    [InlineData("+OPL", 0)]
    [InlineData("+FILES", -1)]
    [InlineData("+FILES", 99)]
    public async Task AnAnswerTheQuestionDoesntTakeIsNeverSent(string name, int option)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _rig.Runner.MakePartitionAsync(_rig.Disk(), _rig.Setup, new FileAnswer(option, 0, name), new Progress<CardNews>(), CancellationToken.None));
        Assert.Empty(_rig.Bay.PartitionsMade);
    }

    [Theory]
    [InlineData(BayWire.StatusNoSpace, "There isn't room for an 8 GB partition", "The hard disk's free space is in smaller pieces. Choose a smaller size.")]
    [InlineData(
        BayWire.StatusTooLarge, "There isn't room for an 8 GB partition",
        "New partitions stay in the PS2's part of the hard disk. Choose a smaller size.")]
    [InlineData(BayWire.StatusExists, "The hard disk has a partition named +FILES already", "Nothing was changed.")]
    [InlineData(BayWire.StatusBusy, "+FILES wasn't made", "Loadout Bay is installing a game, so the hard disk's partitions have to wait.")]
    [InlineData(BayWire.StatusNotImplemented, "+FILES wasn't made", "This Loadout Bay is too old to make or remove partitions on the PS2's hard disk. Update Loadout Bay.")]
    [InlineData(BayWire.StatusIo, "+FILES wasn't made", "The hard disk didn't take the change, so the partition +FILES wasn't made. The disk may be failing.")]
    public async Task ARefusedMakeSaysWhy(int status, string headline, string detail)
    {
        _rig.Bay.PartMakeStatus = status;
        var result = await _rig.MakeAsync(_rig.Disk(), "+FILES", 8192);
        Assert.Equal((CardNewsKind.Error, headline, detail), Said(result));
        Assert.True(result is { Opens: null, ReadAgain: true, DiskChanged: true });
        Assert.False(_rig.IsListed("+FILES"));
    }

    // It may come yet, so nothing looks at the list and nothing says that it wasn't made.
    [Fact]
    public async Task AMakeTheDiskTookOnlyAPartOfMayStillAppear()
    {
        _rig.Bay.PartMakeStatus = BayWire.StatusChangeHeld;
        _rig.Bay.Commands.Clear();
        var result = await _rig.MakeAsync(_rig.Disk(), "+FILES", 1024);
        Assert.Equal(
            (CardNewsKind.Warn, "+FILES may still appear",
                "The hard disk didn't finish a change, so the partition +FILES isn't ready. It may still appear when Loadout Bay next starts: remove it then. The disk may be failing."),
            Said(result));
        Assert.True(result is { Opens: null, ReadAgain: true, DiskChanged: true });
        Assert.DoesNotContain(BayWire.CommandPartRepair, _rig.Bay.Commands);
    }

    [Fact]
    public async Task ARepairTheDiskTookOnlyAPartOfDidntFinish()
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        var looks = 0;
        _rig.Bay.BeforeCommand = command => _rig.Bay.PartRepairStatus = command == BayWire.CommandPartRepair && ++looks == 2 ? BayWire.StatusChangeHeld : 0;

        var result = await _rig.RepairAsync(plan);

        Assert.Equal(FilesTexts.RepairNotFinished, result.News);
        Assert.True(result is { ReadAgain: true, DiskChanged: true });
    }

    [Fact]
    public async Task AMakePastTheLimitNamesIt()
    {
        var disk = _rig.Disk() with { LimitBytes = 128 * Gb };
        _rig.Bay.PartMakeStatus = BayWire.StatusTooLarge;
        Assert.Equal(
            (CardNewsKind.Error, "There isn't room for a 1 GB partition",
                "New partitions stay in the first 128 GB of the hard disk, the part Sony's HDD Browser can read. Choose a smaller size."),
            Said(await _rig.MakeAsync(disk, "+FILES", 1024)));
    }

    [Fact]
    public async Task ADiskThatBecameAPcsToo()
    {
        var disk = _rig.Disk();
        _rig.Bay.PartitionsOnApaJail = true;
        Assert.Equal((CardNewsKind.Error, "+FILES wasn't made", FilesTexts.SharedDisk), Said(await _rig.MakeAsync(disk, "+FILES", 1024)));
    }

    // The disk failed as Loadout Bay prepared it, and again as it was to be taken away.
    [Fact]
    public async Task AHalfMadePartitionIsSaidToBeThere()
    {
        var disk = _rig.Disk();
        _rig.Bay.PartMakeStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                _rig.Bay.Partitions!.Add(new("+FILES", 1024));
                _rig.Opens("+FILES", opens: false);
            }
        };
        Assert.Equal(
            (CardNewsKind.Error, "Making +FILES didn't finish", "It is on the hard disk, but it can't be opened. Remove it, then make it again."),
            Said(await _rig.MakeAsync(disk, "+FILES", 1024)));
    }

    // It is in the list after an error, and opens, or nobody could tell whether it does.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMakeThatLeftAPartitionAfterAnErrorNeverSaysThatItWasntMade(bool lookFails)
    {
        var disk = _rig.Disk();
        _rig.Bay.PartMakeStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                _rig.Bay.Partitions!.Add(new("+FILES", 1024));
                _rig.Opens("+FILES");
                _rig.Bay.PlaceSpaceStatus = lookFails ? BayWire.StatusIo : 0;
            }
        };
        Assert.Equal(
            (CardNewsKind.Error, "Making +FILES didn't finish", "It is on the hard disk, but the disk gave an error before it was ready. Remove it, then make it again."),
            Said(await _rig.MakeAsync(disk, "+FILES", 1024)));
    }

    [Theory]
    [InlineData(BayWire.CommandPartRepair)]
    [InlineData(BayWire.CommandPartList)]
    public async Task AMakeNobodyCouldLookAtAfterItsErrorIsNotKnown(uint lost)
    {
        var disk = _rig.Disk();
        _rig.Bay.PartMakeStatus = BayWire.StatusIo;
        _rig.Bay.Commands.Clear();
        _rig.Bay.HangUpOn = (lost, 1);
        var result = await _rig.MakeAsync(disk, "+FILES", 1024);
        Assert.Equal(
            (CardNewsKind.Warn, "Loadout doesn't know whether +FILES was made",
                "The hard disk gave an error, and Loadout couldn't look at it after that. Connect again to see what's there."),
            Said(result));
        Assert.True(result is { Opens: null, ReadAgain: true, DiskChanged: true });
    }

    // Only a whole list means that the disk may be failing.
    [Theory]
    [InlineData(BayPartitionListState.Repairable, " The hard disk's list of games needs a repair.")]
    [InlineData(BayPartitionListState.Broken, " Loadout can't use the hard disk's list of games.")]
    public async Task ABrokenListIsWhatIsSaidAfterADiskError(BayPartitionListState state, string more)
    {
        var disk = _rig.Disk();
        _rig.Bay.PartitionListState = state;
        var result = await _rig.MakeAsync(disk, "+FILES", 1024);
        Assert.Equal((CardNewsKind.Warn, "Loadout doesn't know whether +FILES was made", "The hard disk gave an error." + more + " Connect again to see what's there."), Said(result));
        Assert.Equal([0U], _rig.Bay.PartitionRepairs);
        Assert.Contains(_rig.Rig.Log.Recent, line => line.Contains("The hard disk's list of games and partitions: ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMakeWhoseAnswerNeverCameIsToldByTheNextRead(bool done)
    {
        var disk = _rig.Disk();
        _rig.Bay.Commands.Clear();
        _rig.Bay.HangUpOn = (BayWire.CommandPartMake, 1);
        _rig.Bay.HangUpAfterDoing = done;
        var result = await _rig.MakeAsync(disk, "+FILES", 1024);
        Assert.Equal(
            (CardNewsKind.Warn, "Loadout doesn't know whether +FILES was made", "The connection to Loadout Bay was lost. Connect again to see what's there."), Said(result));
        Assert.True(result is { Opens: null, ReadAgain: true, DiskChanged: true });
        _rig.Bay.HangUpOn = null;
        Assert.Equal(done, _rig.Disk().Partitions.Any(each => each.Name == "+FILES"));
    }

    [Fact]
    public async Task AConnectionLostBeforeItSaysThatNothingWasMade()
    {
        var disk = _rig.Disk();
        _rig.Rig.ConnectFails = new LoadoutBayException("No answer.");
        Assert.Equal((CardNewsKind.Error, "+FILES wasn't made", "No answer."), Said(await _rig.MakeAsync(disk, "+FILES", 1024)));
    }

    [Fact]
    public async Task ACancelIsHeardOnlyBeforeIt()
    {
        var disk = _rig.Disk();
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartMake)
            {
                stop.Cancel();
            }
        };
        Assert.Equal(CardNewsKind.Ok, (await _rig.MakeAsync(disk, "+FILES", 1024, stop.Token)).News.Kind);
        Assert.Equal((CardNewsKind.Warn, "No partition was made", "You stopped it before anything was changed."), Said(await _rig.MakeAsync(disk, "+OTHER", 1024, stop.Token)));
        Assert.False(_rig.IsListed("+OTHER"));
    }

    [Fact]
    public async Task NothingIsMadeOnAnotherPs2()
    {
        var disk = _rig.Disk();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        var result = await _rig.MakeAsync(disk, "+FILES", 1024);
        Assert.Equal((CardNewsKind.Warn, Ps2Texts.AnswersAt(Host), "Nothing was changed. Connect again to see what's there."), Said(result));
        Assert.Empty(_rig.Bay.PartitionsMade);
    }

    // Without an ID nobody can tell it from another: nothing is made, and the words don't say that it is one.
    [Fact]
    public async Task NothingIsMadeOnAPs2NobodyCanTell()
    {
        var disk = _rig.Disk();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("console_id=", "was_id=", StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Warn, "This may be another PS2"), ((await _rig.MakeAsync(disk, "+FILES", 1024)).News is var news ? (news.Kind, news.Headline) : default));
        Assert.Empty(_rig.Bay.PartitionsMade);
    }

    // ---- The repair of the disk's list ----

    [Fact]
    public async Task ARepairIsAskedAboutAndThenMade()
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();

        Assert.Equal([0U], _rig.Bay.PartitionRepairs);
        Assert.Null(plan.Result);
        Assert.Equal(("Repair the hard disk's list of games?", true, "_Repair"), (plan.Question!.Title, plan.Question.CancelIsDefault, plan.Question.Confirm));
        Assert.StartsWith("Your game stays as it is", plan.Question.Body, StringComparison.Ordinal);

        var result = await _rig.RepairAsync(plan);
        Assert.Equal([0U, 0U, 1U], _rig.Bay.PartitionRepairs);
        Assert.Equal((CardNewsKind.Ok, "The hard disk's list of games is repaired", "Your game is there."), Said(result));
        Assert.True(result is { ReadAgain: true, DiskChanged: true, AgainRepair: null });
        Assert.Equal(["Looking at the hard disk's list of games", "Repairing the hard disk's list of games"], _rig.Told.Select(news => news.Headline));
        Assert.Contains(_rig.Disk().Partitions, each => each.Name == Name);
    }

    [Theory]
    [InlineData(BayPartitionListState.Whole, CardNewsKind.Info, "The list doesn't need a repair any more")]
    [InlineData(BayPartitionListState.Broken, CardNewsKind.Error, "Loadout can't use the hard disk's list of games")]
    public async Task AListThatNeedsNoneOrCantHaveOneHasNoQuestion(BayPartitionListState state, CardNewsKind kind, string headline)
    {
        _rig.Bay.PartitionListState = state;
        var plan = await _rig.PlanRepairAsync();
        Assert.Null(plan.Question);
        Assert.Equal((kind, headline, state), (plan.Result!.News.Kind, plan.Result.News.Headline, plan.Check!.State));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.RepairAsync(plan));
        Assert.Equal([0U], _rig.Bay.PartitionRepairs);
    }

    // The yes was to other numbers, or to another kind.
    [Theory]
    [InlineData("game")]
    [InlineData("kind")]
    [InlineData("back")]
    [InlineData("whole")]
    [InlineData("broken")]
    public async Task AListThatIsAnotherByThenIsNotRepaired(string what)
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        _rig.Bay.PartitionRepairKind = BayPartitionRepairKind.Gap;
        _rig.Bay.PartitionsAfterTheGap = (1, 1);
        var plan = await _rig.PlanRepairAsync();
        switch (what)
        {
            case "game":
                _rig.Bay.Partitions!.Add(new("PP.SLES-1..B", 4096, FakePartitionKind.Game));
                break;
            case "kind":
                _rig.Bay.PartitionRepairKind = BayPartitionRepairKind.Last;
                break;
            case "back":
                _rig.Bay.PartitionsAfterTheGap = (1, 2);
                break;
            default:
                _rig.Bay.PartitionListState = what == "whole" ? BayPartitionListState.Whole : BayPartitionListState.Broken;
                break;
        }

        var result = await _rig.RepairAsync(plan);

        Assert.Equal([0U, 0U], _rig.Bay.PartitionRepairs);
        Assert.Equal(what is "whole" or "broken", result.AgainRepair is null);
        if (result.AgainRepair is { } again)
        {
            Assert.NotEqual(plan.Question!.Body, again.Question!.Body + "x");
            Assert.Equal("The hard disk's list of games is repaired", (await _rig.RepairAsync(again)).News.Headline);
        }
    }

    [Fact]
    public async Task NoListIsRepairedOnAnotherPs2()
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        Assert.Equal(Ps2Texts.AnswersAt(Host), (await _rig.RepairAsync(plan)).News.Headline);
        Assert.Equal([0U], _rig.Bay.PartitionRepairs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARepairWhoseEndDidntComeIsNotFinished(bool lost)
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        if (lost)
        {
            _rig.Bay.Commands.Clear();
            _rig.Bay.HangUpOn = (BayWire.CommandPartRepair, 2);
        }
        else
        {
            var looks = 0;
            _rig.Bay.BeforeCommand = command => _rig.Bay.PartRepairStatus = command == BayWire.CommandPartRepair && ++looks == 2 ? BayWire.StatusIo : 0;
        }

        var result = await _rig.RepairAsync(plan);
        Assert.Equal(FilesTexts.RepairNotFinished, result.News);
        Assert.True(result is { ReadAgain: true, DiskChanged: true });
    }

    // The yes went out, and an answer came that Loadout can't read: the list may be repaired by then. One to the look before it changed nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerThatCantBeReadIsAnUnfinishedRepairOnlyAfterTheYes(bool sent)
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        _rig.Bay.PartRepairAnswer = confirmed => confirmed == sent ? "nothing=1\n" : null;
        var result = await _rig.RepairAsync(plan);
        Assert.Equal(sent, _rig.Bay.PartitionRepairs.Contains(1U));
        Assert.Equal(sent ? "The repair didn't finish" : "Loadout couldn't look at the hard disk's list of games", result.News.Headline);
        Assert.Equal((sent, sent), (result.ReadAgain, result.DiskChanged));
    }

    // Whatever fails before the yes is sent changed nothing.
    [Fact]
    public async Task ALookThatFailsSaysThatNothingWasChanged()
    {
        _rig.Bay.PartRepairStatus = BayWire.StatusBusy;
        Assert.Equal(
            (CardNewsKind.Error, "Loadout couldn't look at the hard disk's list of games",
                "Loadout Bay is installing a game, so the check of the hard disk has to wait. Nothing was changed."),
            Said((await _rig.PlanRepairAsync()).Result!));
        _rig.Bay.PartRepairStatus = 0;
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        _rig.Bay.PartRepairStatus = BayWire.StatusIo;
        var result = await _rig.RepairAsync(plan);
        Assert.Equal(("Loadout couldn't look at the hard disk's list of games", false), (result.News.Headline, result.DiskChanged));
        Assert.DoesNotContain(1U, _rig.Bay.PartitionRepairs);
    }

    [Fact]
    public async Task AConnectionLostBeforeTheYesWasSentIsNoUnfinishedRepair()
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        _rig.Bay.Commands.Clear();
        _rig.Bay.HangUpOn = (BayWire.CommandPartRepair, 1);
        Assert.Equal("Loadout couldn't look at the hard disk's list of games", (await _rig.RepairAsync(plan)).News.Headline);
        Assert.DoesNotContain(1U, _rig.Bay.PartitionRepairs);
    }

    [Fact]
    public async Task ACancelledRepairIsNeverSent()
    {
        _rig.Bay.PartitionListState = BayPartitionListState.Repairable;
        var plan = await _rig.PlanRepairAsync();
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                stop.Cancel();
            }
        };
        Assert.Equal(FilesTexts.RepairStopped, (await _rig.RepairAsync(plan, stop.Token)).News);
        Assert.DoesNotContain(1U, _rig.Bay.PartitionRepairs);
        Assert.Equal(FilesTexts.RepairStopped, (await _rig.PlanRepairAsync(stop.Token)).Result!.News);
    }
}
