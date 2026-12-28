using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;

namespace Loadout.Files;

/// <summary>What a copy to this PC would bring, and when it asks (<see cref="CopyToPc.PlanAsync"/>).</summary>
public sealed class CopyToPcTests : IDisposable
{
    private readonly CopyRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static string[] Names(CopyToPcPlan plan) => [.. plan.Entries.Select(entry => entry.PcName)];

    [Fact]
    public async Task AFolderIsListedWholeAndStartsWithoutAQuestion()
    {
        _rig.Put("hdd0:+OPL/APPS/CFG/a.cfg", 100);
        _rig.Put("hdd0:+OPL/APPS/CFG/deep/b.cfg", 200);
        _rig.Folder("hdd0:+OPL/APPS/CFG/empty");
        _rig.Put("hdd0:+OPL/APPS/BOOT.ELF", 1000);
        _rig.Put("hdd0:+OPL/APPS/other.bin", 5000);

        var plan = await _rig.PlanAsync(CopyRig.Opl, "APPS", ["BOOT.ELF", "CFG"]);

        Assert.Null(plan.Refusal);
        Assert.Null(plan.Question);
        Assert.Equal((3, 3, 1300L), (plan.Files, plan.Folders, plan.Bytes));
        Assert.Equal(new TransferTime().Of(TransferWay.FromHardDisk, 1300, 3), plan.Time);
        Assert.Equal(["BOOT.ELF", "CFG"], plan.Names);
        Assert.Equal(
            ["BOOT.ELF", "CFG", "CFG\\a.cfg", "CFG\\deep", "CFG\\deep\\b.cfg", "CFG\\empty"], plan.Entries.Select(entry => entry.Shown).Order(StringComparer.Ordinal));
        Assert.All(plan.Entries, entry => Assert.True(entry.Parent < 0 || plan.Entries[entry.Parent].IsFolder));
        Assert.Equal("hdd0:+OPL/APPS/CFG/deep/b.cfg", plan.Entries.Single(entry => entry.PcName == "b.cfg").Ps2Path);
        Assert.Contains(_rig.Told, news => news is { Kind: CardNewsKind.Busy, Headline: "Counting what's in deep" });
        // Nothing was made here, and the connection was closed again.
        Assert.Empty(_rig.OnDisk());
        Assert.Null(_rig.Turn.Holder);
    }

    [Theory]
    [InlineData(39, false)]
    [InlineData(60, true)]
    public async Task ACopyFromTheStickAsksFromTwoMinutesOn(int megabytes, bool asks)
    {
        _rig.PutSize("mass0:/GAME.ISO", megabytes * 1024L * 1024);

        var plan = await _rig.PlanAsync(Place.Stick);

        Assert.Equal(asks, plan.Question is not null);
        if (plan.Question is { } question)
        {
            Assert.Equal("Copy GAME.ISO to this PC?", question.Title);
            Assert.Equal(
                "Copying 60 MB takes about 2 minutes, as the PS2's USB ports are slow. Until it's done, Loadout can't do anything else on the PS2. You can stop it while it copies.",
                question.Body);
            Assert.Equal((CardQuestionKind.Question, false, "_Copy", "Cancel"), (question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
            Assert.Null(question.Picker);
        }
    }

    [Fact]
    public async Task TheAskingBeginsAtItsOwnTime()
    {
        // A session that measured 1,000,000 bytes a second: 119.75 s and a quarter for the file.
        _rig.Time.Learn(TransferWay.FromStick, 100_000_000, 0, TimeSpan.FromSeconds(100));
        _rig.PutSize("mass0:/A.BIN", 119_750_000);
        Assert.NotNull((await _rig.PlanAsync(Place.Stick)).Question);

        _rig.PutSize("mass0:/A.BIN", 119_749_000);
        Assert.Null((await _rig.PlanAsync(Place.Stick)).Question);
    }

    [Fact]
    public async Task TheHardDiskAndACardNeverAskForTheTimeAlone()
    {
        _rig.PutSize("hdd0:+OPL/GAME.ISO", 3L << 30);
        Assert.Null((await _rig.PlanAsync(CopyRig.Opl)).Question);

        _rig.Bay.Cards[0] = new FakeCard(megabytes: 64).WithFile("big.bin", new byte[12 << 20]);
        var card = await _rig.PlanAsync(Place.Card(0));
        Assert.True(card.Time > TimeSpan.FromMinutes(2));
        Assert.Null(card.Question);
    }

    [Fact]
    public async Task FilesThatAreThereBringOneQuestionWithThreeAnswers()
    {
        _rig.Put("hdd0:+OPL/a.bin", 3 << 20);
        _rig.Put("hdd0:+OPL/CFG/b.cfg", 1 << 20);
        _rig.Put("hdd0:+OPL/new.bin", 1 << 20);
        _rig.OnPc("A.BIN");
        _rig.OnPc("CFG\\b.cfg");
        _rig.OnPc("CFG\\mine.txt");

        var plan = await _rig.PlanAsync(CopyRig.Opl);

        var question = plan.Question!;
        Assert.Equal("Replace 2 files on this PC?", question.Title);
        Assert.Equal("These are in " + _rig.To + " already.", question.Body);
        Assert.Equal(["CFG\\b.cfg", "a.bin"], question.Items.Order(StringComparer.Ordinal));
        Assert.Equal("Already on this PC", question.Picker!.Label);
        Assert.Equal(
            ["Replace them (the old ones go to the Recycle Bin)", "Keep both (the copies get (2) in their names)", "Skip them"], question.Picker.Options);
        Assert.Equal(0, question.Picker.Selected);

        // Each answer tells its own copy; a folder that is there is no question.
        Assert.Equal(question.Body, question.Show!(new FileAnswer(1, 0, string.Empty)).Body);
        var skips = question.Show(new FileAnswer(2, 0, string.Empty));
        Assert.EndsWith(" already.", skips.Body, StringComparison.Ordinal);
        Assert.True(skips.CanConfirm);
    }

    [Theory]
    [InlineData(true, "Replace it (the old one goes to the Recycle Bin)")]
    [InlineData(false, "Replace it (the old one is deleted for good: this drive has no Recycle Bin)")]
    public async Task OneFileIsAskedAboutByName(bool bin, string replace)
    {
        _rig.HasRecycleBin = bin;
        _rig.Put("hdd0:+OPL/BOOT.ELF");
        _rig.OnPc("BOOT.ELF");

        var question = (await _rig.PlanAsync(CopyRig.Opl)).Question!;

        Assert.Equal("Replace BOOT.ELF on this PC?", question.Title);
        Assert.StartsWith("It's in " + _rig.To + " already.", question.Body, StringComparison.Ordinal);
        Assert.Equal([replace, "Keep both (the copy gets (2) in its name)", "Skip it"], question.Picker!.Options);
        // With nothing left to copy, no time.
        Assert.Equal("It's in " + _rig.To + " already.", question.Show!(new FileAnswer(2, 0, string.Empty)).Body);
    }

    [Fact]
    public async Task SeveralOldFilesWithoutARecycleBinSaySo()
    {
        _rig.HasRecycleBin = false;
        _rig.Put("hdd0:+OPL/a");
        _rig.Put("hdd0:+OPL/b");
        _rig.OnPc("a");
        _rig.OnPc("b");

        Assert.Equal(
            "Replace them (the old ones are deleted for good: this drive has no Recycle Bin)", (await _rig.PlanAsync(CopyRig.Opl)).Question!.Picker!.Options[0]);
    }

    [Fact]
    public async Task ASlowCopyOverOldFilesIsOneQuestion()
    {
        _rig.PutSize("mass0:/GAME.ISO", 600L << 20);
        _rig.PutSize("mass0:/small.bin", 1 << 20);
        _rig.OnPc("GAME.ISO");

        var question = (await _rig.PlanAsync(Place.Stick)).Question!;

        Assert.Equal("Replace GAME.ISO on this PC?", question.Title);
        Assert.Equal(
            "It's in " + _rig.To + " already. Copying 601 MB takes about 20 minutes, as the PS2's USB ports are slow. "
                + "Until it's done, Loadout can't do anything else on the PS2. You can stop it while it copies.",
            question.Body);
        Assert.EndsWith(" already.", question.Show!(new FileAnswer(2, 0, string.Empty)).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ManyOldFilesAreListedUpToAHundred()
    {
        for (var i = 0; i < 130; i++)
        {
            _rig.Put($"hdd0:+OPL/{i:000}.bin");
            _rig.OnPc($"{i:000}.bin");
        }

        var question = (await _rig.PlanAsync(CopyRig.Opl)).Question!;

        Assert.Equal("Replace 130 files on this PC?", question.Title);
        Assert.Equal(101, question.Items.Count);
        Assert.Equal("and 30 more", question.Items[^1]);
    }

    [Fact]
    public async Task WithoutRoomNothingBegins()
    {
        _rig.PutSize("hdd0:+OPL/GAME.ISO", 1503238554);
        _rig.Free = 966367642;

        var refusal = (await _rig.PlanAsync(CopyRig.Opl)).Refusal!;

        Assert.Equal(CardNewsKind.Error, refusal.News.Kind);
        Assert.Equal("There isn't room on this PC's drive " + Path.GetPathRoot(_rig.To)![..2], refusal.News.Headline);
        Assert.Equal("The copy needs 1.4 GB, and 922 MB is free there. Nothing was copied.", refusal.News.Detail);

        // A drive that doesn't say isn't in the way.
        _rig.Free = null;
        Assert.Null((await _rig.PlanAsync(CopyRig.Opl)).Refusal);
    }

    [Fact]
    public async Task TheLastByteOfRoomCounts()
    {
        _rig.Put("hdd0:+OPL/a.bin", 4097);
        _rig.Free = 8192;
        Assert.Null((await _rig.PlanAsync(CopyRig.Opl)).Refusal);
        _rig.Free = 8191;
        Assert.NotNull((await _rig.PlanAsync(CopyRig.Opl)).Refusal);
    }

    [Fact]
    public async Task AnAnswerWithoutRoomIsOffAndTheOneWithRoomIsOn()
    {
        _rig.PutSize("hdd0:+OPL/GAME.ISO", 1L << 30);
        _rig.Put("hdd0:+OPL/new.bin");
        _rig.OnPc("GAME.ISO");
        _rig.Free = 1 << 20;

        var plan = await _rig.PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        var drive = Path.GetPathRoot(_rig.To)![..2];
        var replace = plan.Question!.Show!(FileAnswer.Yes);
        Assert.Equal(
            (false, true, "There isn't room on this PC's drive " + drive + " for this: it needs 1 GB, and 1 MB is free there."),
            (replace.CanConfirm, replace.NoteWarns, replace.Note));
        Assert.Equal((replace.Note, true), (plan.Question.Note, plan.Question.NoteWarns));
        Assert.False(plan.Question.Show(new FileAnswer(1, 0, string.Empty)).CanConfirm);
        var skip = plan.Question.Show(new FileAnswer(2, 0, string.Empty));
        Assert.Equal((true, false, string.Empty), (skip.CanConfirm, skip.NoteWarns, skip.Note));

        // Where skipping leaves nothing to copy, there is nothing to ask.
        Assert.NotNull((await _rig.PlanAsync(CopyRig.Opl, names: ["GAME.ISO"])).Refusal);
    }

    [Fact]
    public async Task AFileOfFourGigabytesOrMoreIsNeverInTheBytesOrTheTime()
    {
        _rig.PutSize("mass0:/Movies/film.mkv", 1L << 32);
        _rig.PutSize("mass0:/Movies/edge.bin", uint.MaxValue);
        _rig.PutSize("mass0:/Movies/last.bin", uint.MaxValue - 1L);

        var plan = await _rig.PlanAsync(Place.Stick, "Movies");

        Assert.Equal(["edge.bin", "film.mkv"], plan.Big.Order(StringComparer.Ordinal));
        Assert.Equal((1, uint.MaxValue - 1L), (plan.Files, plan.Bytes));

        var only = await _rig.PlanAsync(Place.Stick, "Movies", ["film.mkv"]);
        Assert.Equal(
            (CardNewsKind.Warn, "Nothing was copied", "film.mkv is 4 GB or more, and Loadout Bay copies only smaller files."),
            (only.Refusal!.News.Kind, only.Refusal.News.Headline, only.Refusal.News.Detail));
    }

    [Fact]
    public async Task NamesWindowsCantTakeAndNamesThatMeetGetTheirOwn()
    {
        _rig.Put("hdd0:+OPL/AUX");
        _rig.Put("hdd0:+OPL/SAVE");
        _rig.Put("hdd0:+OPL/Save");
        _rig.Put("hdd0:+OPL/save (2)");
        _rig.Put("hdd0:+OPL/con.txt");
        _rig.Put("hdd0:+OPL/x.loadout-new");
        _rig.Put("hdd0:+OPL/dir/AUX");

        var plan = await _rig.PlanAsync(CopyRig.Opl);

        Assert.Equal(
            ["SAVE", "Save (3)", "_AUX", "_AUX", "_con.txt", "dir", "save (2)", "x.loadout-new_"], Names(plan).Order(StringComparer.Ordinal));
        Assert.Null(plan.Question);
    }

    [Fact]
    public async Task ASecondCopyAsksAboutTheNamesTheFirstGave()
    {
        _rig.Put("hdd0:+OPL/AUX");
        _rig.Put("hdd0:+OPL/SAVE");
        _rig.Put("hdd0:+OPL/Save");
        await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        Assert.Equal("Replace 3 files on this PC?", (await _rig.PlanAsync(CopyRig.Opl)).Question!.Title);
    }

    [Fact]
    public async Task AFileNeverGoesInPlaceOfAFolderNorAFolderOfAFile()
    {
        _rig.Put("hdd0:+OPL/one");
        _rig.Put("hdd0:+OPL/two/x.bin");
        _rig.OnPc("one\\mine.txt");
        _rig.OnPc("two");

        var plan = await _rig.PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Question);
        Assert.Equal(["one (2)", "two (2)", "x.bin"], Names(plan).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AFolderThatCantBeReadRefusesTheCopy()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/b.cfg");
        var from = await _rig.ReadAsync(CopyRig.Opl);
        _rig.Bay.FailListingAfter(1);

        var refusal = (await _rig.PlanAsync(from)).Refusal!;

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't read what's in CFG", true), (refusal.News.Kind, refusal.News.Headline, refusal.ReadAgain));
        Assert.EndsWith(" Nothing was copied.", refusal.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("hdd0:", refusal.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherStickOrNoneWhileItCountsRefusesTheCopy()
    {
        _rig.Put("mass0:/CFG/a.cfg");
        var from = await _rig.ReadAsync(Place.Stick);
        _rig.PutIn(CopyRig.AnotherStick);

        var refusal = (await _rig.PlanAsync(from)).Refusal!;

        Assert.Equal(
            (CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it", "Nothing was copied. Check the files and try again.", true),
            (refusal.News.Kind, refusal.News.Headline, refusal.News.Detail, refusal.ReadAgain));

        _rig.Bay.PathListStatus = _ => BayWire.StatusNoDevice;
        refusal = (await _rig.PlanAsync(from)).Refusal!;
        Assert.Equal(
            (CardNewsKind.Error, "The USB stick isn't in the PS2 any more", "Nothing was copied. Put it back, then Connect again."),
            (refusal.News.Kind, refusal.News.Headline, refusal.News.Detail));
    }

    [Fact]
    public async Task ACancelWhileItCountsCopiesNothing()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/deep/a.cfg");
        var from = await _rig.ReadAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (_, _) => cancel.Cancel();

        var refusal = (await _rig.PlanAsync(from, ct: cancel.Token)).Refusal!;

        Assert.Equal((CardNewsKind.Warn, "Copy stopped", "Nothing was copied."), (refusal.News.Kind, refusal.News.Headline, refusal.News.Detail));
        Assert.Null(_rig.Turn.Holder);
    }

    [Fact]
    public async Task OnlyWhatTheFolderListsCanBeCopied()
    {
        _rig.Put("hdd0:+OPL/a.cfg");
        await Assert.ThrowsAsync<ArgumentException>(() => _rig.PlanAsync(CopyRig.Opl, names: ["a.cfg", "b.cfg"]));
        await Assert.ThrowsAsync<ArgumentException>(() => _rig.PlanAsync(CopyRig.Opl, names: []));
    }
}
