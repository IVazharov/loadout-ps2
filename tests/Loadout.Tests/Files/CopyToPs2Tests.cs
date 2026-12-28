using System.Globalization;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>What a copy to the PS2 would send, and its one question (<see cref="CopyToPs2.PlanAsync"/>).</summary>
public sealed class CopyToPs2Tests : IDisposable
{
    private const string HosdMenu = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";
    private const string SlowEnd = ", as the PS2's USB ports are slow. Until it's done, Loadout can't do anything else on the PS2. You can stop it while it copies.";
    private const string LastWay = "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first.";
    private const string LinkReason = "It is a link to another folder.";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static readonly Place Sysconf = new(PlaceKind.Partition, "__sysconf");
    private static readonly BayVerdict Free = new(BayPathClass.Free, string.Empty);

    // At noon here, so that the day is the same everywhere.
    private static readonly DateTime New = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
    private static readonly DateTime Old = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();

    private readonly CopyRig _rig = new();
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-to-ps2-").FullName;
    private readonly List<PcItem> _items = [];
    private readonly List<PcLeftOut> _leftOut = [];
    private readonly List<CardNews> _told = [];
    private SetupSnapshot _setup = Snapshot(PlusOplInfo);
    private UnfinishedParts? _unfinished;
    private IReadOnlyList<FileCopy>? _kept;
    private long? _pcFree = 1L << 40;
    private FilesLimits _limits = FilesLimits.Default;

    public CopyToPs2Tests()
    {
        _rig.Bay.PathClock = Old;
        foreach (var partition in new[] { "+OPL", "__sysconf", "__common", "+FILES" })
        {
            _rig.Bay.PathFolders.Add("hdd0:" + partition);
            RoomIn("hdd0:" + partition, 4L << 30);
        }
    }

    public void Dispose()
    {
        _rig.Dispose();
        TempDirectory.Delete(_root);
    }

    // ---- The scene ----

    private void RoomIn(string root, long free) => _rig.Bay.PlaceSpaces[root] = new(64L << 30, free, 8192, true, 0);

    // A file on this PC, or as far as a plan looks at it; the 10,000 of one test aren't on the disk.
    private int Add(string name, long size = 10, int parent = -1)
    {
        _items.Add(new PcItem(parent, Path.Combine(_root, "none", name), name, false, size, New));
        return _items.Count - 1;
    }

    private int AddFolder(string name, int parent = -1)
    {
        _items.Add(new PcItem(parent, Path.Combine(_root, "none", name), name, true, 0, New));
        return _items.Count - 1;
    }

    // A file that is really there, with this text in it.
    private void AddText(string name, string text, int parent = -1)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        _items.Add(new PcItem(parent, path, name, false, text.Length, New));
    }

    private void Judges(Func<string, BayVerdict?> verdict) => _rig.Bay.Verdicts = path => verdict(path) ?? Free;

    private static BayVerdict Asks(string reason) => new(BayPathClass.Confirm, reason);

    private static BayVerdict Never(string reason) => new(BayPathClass.Never, reason);

    private static bool Is(string path, string name) => path.EndsWith("/" + name, StringComparison.Ordinal);

    private async Task<CopyToPs2Plan> PlanAsync(Place place, string inner = "", FilesContext? context = null) =>
        await PlanAsync(await _rig.ReadAsync(place, inner), context);

    private async Task<CopyToPs2Plan> PlanAsync(FolderRead into, FilesContext? context = null, CancellationToken ct = default)
    {
        using var bay = await _rig.ConnectAsync(CancellationToken.None);
        var copies = new PcCopies(() => Path.Combine(_root, "PS2 Files"), new FilesStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite"))), _rig.Clock);
        return await CopyToPs2.PlanAsync(
            bay, into, new PcItems(_items, _leftOut) { Kept = _kept }, context ?? new FilesContext(_setup, null, null), copies, _rig.Time, _limits,
            new Hears(_told), ct, _ => _pcFree, _unfinished).WaitAsync(Limit, CancellationToken.None);
    }

    private static string[] Paths(IEnumerable<Ps2Entry> entries) => [.. entries.Select(entry => entry.Inner)];

    private static CardView View(CopyToPs2Plan plan, int option) => plan.Question!.Show!(new FileAnswer(option, 0, string.Empty));

    // The question's "Not copied" lines, without that start; none for no question.
    private static string[] NotCopied(CopyToPs2Plan plan) =>
        [.. (plan.Question?.Items ?? []).Where(item => item.StartsWith("Not copied: ", StringComparison.Ordinal)).Select(item => item["Not copied: ".Length..])];

    private FakeCard Card()
    {
        var card = new FakeCard();
        _rig.Bay.Cards[0] = card;
        return card;
    }

    // The page's read of memory card 1, its files each in a top folder.
    private FilesContext CardContext(params string[] files) => new(
        _setup,
        CardFacts.OfPs2Slot(
            0,
            _setup,
            files.GroupBy(file => file.Split('/')[0]).ToDictionary(folder => folder.Key, folder => (IReadOnlyList<string>)[.. folder.Select(file => file.Split('/')[1])]),
            []),
        null);

    // ---- When it asks ----

    [Fact]
    public async Task ThreeNewFilesAreSentWithoutAQuestion()
    {
        Add("a.bin", 100);
        Add("b.bin", 0);
        Add("c.bin", 300);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        Assert.Null(plan.Question);
        Assert.Equal(["a.bin", "b.bin", "c.bin"], Paths(plan.Files));
        Assert.Empty(plan.Folders);
        Assert.All(plan.Files, file => Assert.False(file.Confirmed));
        Assert.Equal(["a.bin", "b.bin", "c.bin"], _rig.Bay.ClassesRequests.Single());
        Assert.Empty(plan.OldFirst(plan.Choice(null)));
        Assert.Equal([plan.Into], plan.Listed);
    }

    [Fact]
    public async Task ANewFolderIsMadeBeforeWhatIsInItAndAnEmptyOneToo()
    {
        var cfg = AddFolder("CFG");
        AddFolder("empty");
        Add("a.cfg", 1, cfg);
        Add("b.cfg", 1, AddFolder("deep", cfg));
        _rig.Folder("hdd0:+OPL/APPS");

        var plan = await PlanAsync(CopyRig.Opl, "APPS");

        Assert.Null(plan.Question);
        Assert.Equal(["APPS/CFG", "APPS/empty", "APPS/CFG/deep"], Paths(plan.Folders));
        Assert.Equal(["APPS/CFG/a.cfg", "APPS/CFG/deep/b.cfg"], Paths(plan.Files));
        Assert.Contains("CFG/deep/", _rig.Bay.ClassesRequests.Single());
    }

    [Fact]
    public async Task AnEmptyFolderThatIsThereIsNothingToDo()
    {
        _rig.Folder("hdd0:+OPL/CFG");
        AddFolder("CFG");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        Assert.Null(plan.Question);
        Assert.Empty(plan.Folders);
        Assert.Empty(plan.Files);
        Assert.Equal(["", "CFG"], plan.Listed.Select(folder => folder.Inner));
    }

    [Theory]
    [InlineData(40, false)]
    [InlineData(60, true)]
    public async Task TheStickAsksFromTwoMinutesOn(int megabytes, bool asks)
    {
        Add("GAME.ISO", megabytes * 1024L * 1024);

        var plan = await PlanAsync(Place.Stick);

        Assert.Single(plan.Files);
        Assert.Equal(asks, plan.Question is not null);
        if (plan.Question is { } question)
        {
            Assert.Equal("Copy GAME.ISO to the USB stick?", question.Title);
            Assert.Equal("This takes about 3 minutes" + SlowEnd, question.Body);
            Assert.Equal((CardQuestionKind.Question, false, "_Copy", "Cancel"), (question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
            Assert.Null(question.Picker);
            Assert.Empty(question.Items);
        }
    }

    [Fact]
    public async Task TheLimitsHoldFromTheirOwnValueOn()
    {
        const long Size = 50_000_000;
        var (to, from) = (_rig.Time.Of(TransferWay.ToStick, Size, 1), _rig.Time.Of(TransferWay.FromStick, Size, 1));
        var tick = TimeSpan.FromTicks(1);
        Add("a.bin", Size);

        _limits = new FilesLimits(1L << 40, from, to);
        Assert.NotNull((await PlanAsync(Place.Stick)).Question);
        _limits = _limits with { AskFrom = to + tick };
        Assert.Null((await PlanAsync(Place.Stick)).Question);

        _rig.PutSize("mass0:/a.bin", Size);
        Assert.Equal(3, (await PlanAsync(Place.Stick)).Answers.Count);
        _limits = _limits with { StickChoiceFrom = from + tick };
        Assert.Equal(2, (await PlanAsync(Place.Stick)).Answers.Count);

        // A file of 4 GB or more isn't copied to this PC, and so takes no time either.
        _rig.PutSize("mass0:/film.mkv", 5L << 30);
        Add("film.mkv");
        Assert.Equal(2, (await PlanAsync(Place.Stick)).Answers.Count);
    }

    [Fact]
    public async Task TheHardDiskNeverAsksForTheTimeAlone()
    {
        Add("GAME.ISO", 3L << 30);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Single(plan.Files);
        Assert.Null(plan.Question);
    }

    // ---- Each sentence and item, alone ----

    [Fact]
    public async Task AFileThatIsThereIsReplacedOnceAsked()
    {
        _rig.Put("hdd0:+OPL/APPS/BOOT.ELF", 1_258_291);
        _rig.Put("hdd0:+OPL/APPS/BOOT.ELF.bak", 5000);

        // This PC's name in another case is that file, under the PS2's spelling.
        Add("boot.elf", 1_363_149);

        var plan = await PlanAsync(CopyRig.Opl, "APPS");

        var question = plan.Question!;
        Assert.Equal("Copy boot.elf to APPS in +OPL?", question.Title);
        Assert.Equal("It is on the PS2 already.", question.Body);
        Assert.Equal(
            [
                "Replaces BOOT.ELF · 1.2 MB of 20 Nov 2026 → 1.3 MB of 26 Nov 2026",
                "Deletes BOOT.ELF.bak · The PS2 keeps the old BOOT.ELF under this name.",
            ],
            question.Items);
        Assert.Equal((CardQuestionKind.Question, false), (question.Kind, question.CancelIsDefault));
        Assert.Equal("Already on the PS2", question.Picker!.Label);
        Assert.Equal(["Replace it (the old one is kept, on the PS2 and on this PC)", "Skip it"], question.Picker.Options);
        Assert.Equal(0, question.Picker.Selected);
        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip], plan.Answers);
        var day = _rig.Clock.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal("This PC's copy goes to " + Path.Combine(_root, "PS2 Files", "Replaced", day, "+OPL", "APPS") + ".", question.Note);
        Assert.False(question.NoteWarns);

        var file = plan.Files.Single();
        Assert.Equal(("APPS/BOOT.ELF", "BOOT.ELF", 5000L, false), (file.Inner, file.Replaces!.Name, file.OlderBak, file.Confirmed));
        Assert.Equal([file], plan.OldFirst(OnPs2Already.ReplaceWithCopy));
        Assert.Equal([file], plan.Sent(OnPs2Already.ReplaceWithCopy));
        Assert.Empty(plan.OldFirst(OnPs2Already.Skip));
        Assert.Empty(plan.Sent(OnPs2Already.Skip));

        var skips = View(plan, 1);
        Assert.Equal(["Skips BOOT.ELF"], skips.Items);
        Assert.Equal("It is on the PS2 already.", skips.Body);
        Assert.Equal(string.Empty, skips.Note);
        Assert.Equal(("_Copy", "_Skip"), (View(plan, 0).Confirm, skips.Confirm));
    }

    // On a memory card Enter cancels the copy, as each write there does something for good. Skip with nothing left writes nothing: Enter presses Skip, whose
    // news then says that nothing was copied and why.
    [Fact]
    public async Task SkipWithNothingLeftOnACardIsPressedByEnter()
    {
        Card().AsksAll = false;
        _rig.Bay.Cards[0]!.WithFile("a.txt", [1, 2, 3]);
        Add("a.txt");

        var plan = await PlanAsync(Place.Card(0));
        Assert.Equal(("_Copy", CardQuestionKind.Warn, true), (plan.Question!.Confirm, plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Contains("Leave the card in the PS2", plan.Question.Body, StringComparison.Ordinal);
        var skips = View(plan, 1);
        Assert.Equal(("_Skip", CardQuestionKind.Question, false, true), (skips.Confirm, skips.Kind, skips.CancelIsDefault, skips.CanConfirm));
        Assert.Equal("It is on the PS2 already.", skips.Body);

        // With another file to send it is a copy as before.
        Add("b.txt");
        skips = View(await PlanAsync(Place.Card(0)), 1);
        Assert.Equal(("_Copy", CardQuestionKind.Question, true), (skips.Confirm, skips.Kind, skips.CancelIsDefault));
        Assert.Contains("Leave the card in the PS2", skips.Body, StringComparison.Ordinal);
    }

    // The same in a folder that is added: its own listing left the name out. It may be somebody's .part, of which there would be no
    // copy: the file is sent only where a change of Loadout's still recorded was writing it.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task ABakWithAPathTooLongInAFolderThatIsAddedIsCounted(bool there, bool ours)
    {
        var folder = string.Join('/', Enumerable.Repeat(new string('f', 59), 3));
        var name = new string('n', 253 - ("hdd0:+OPL/" + folder + "/CFG/").Length);
        name = name[..Math.Min(name.Length, 59)];
        var path = "hdd0:+OPL/" + folder + "/CFG/" + name;
        Assert.InRange(path.Length, 252, 255);
        _rig.Put(path);
        if (there)
        {
            _rig.Put(path + ".bak");
        }

        _unfinished = ours ? new UnfinishedParts(CopyRig.Opl, [path["hdd0:+OPL/".Length..]], []) : null;
        Add(name, 10, AddFolder("CFG"));

        var plan = await PlanAsync(CopyRig.Opl, folder);
        Assert.Equal(ours, plan.Question!.Items.Contains("Deletes 2 older .part and .bak files in CFG"));
        Assert.Equal(there && !ours ? ["CFG\\" + name + " \u00B7 " + FilesTexts.WouldDeleteUnseen(name + ".part")] : [], NotCopied(plan));
    }

    // A .bak or .part whose path is too long for a listing would go too, where the listing left a name out. No copy can be made of
    // it: a .part that may be somebody's stops its file, new or not; one of Loadout's own, and the older .bak, are told.
    [Theory]
    [InlineData(true, true, 253, false)]
    [InlineData(true, true, 253, true)]
    [InlineData(true, false, 253, false)]
    [InlineData(false, true, 253, false)]
    [InlineData(false, true, 253, true)]
    [InlineData(false, true, 251, false)]
    [InlineData(false, true, 255, false)]
    [InlineData(false, true, 250, false)]
    public async Task ABakOrPartWithAPathTooLongIsTold(bool replaces, bool leftOut, int length, bool ours)
    {
        var folder = string.Join('/', Enumerable.Repeat(new string('f', 59), 3)) + "/" + new string('g', 10);
        var name = new string('n', length - "hdd0:+OPL/".Length - folder.Length - 1);
        _rig.Folder("hdd0:+OPL/" + folder);
        if (replaces)
        {
            _rig.Put("hdd0:+OPL/" + folder + "/" + name);
        }

        if (leftOut)
        {
            _rig.Put("hdd0:+OPL/" + folder + "/" + (length == 250 ? "Film " : name + (replaces ? ".bak" : ".part")));
        }

        _unfinished = ours ? new UnfinishedParts(CopyRig.Opl, [folder + "/" + name], []) : null;
        Add(name);
        Add("b");
        var plan = await PlanAsync(CopyRig.Opl, folder);
        var items = plan.Question?.Items ?? [];

        const string Unseen = " · It may be there: its path is too long for Loadout to see. ";
        var stops = leftOut && !ours && length > 250;
        Assert.Equal(stops ? [name + " · " + FilesTexts.WouldDeleteUnseen(name + ".part")] : [], NotCopied(plan));
        Assert.Equal(!stops, plan.Files.Any(file => file.Source.Name == name));
        Assert.Equal(leftOut && ours && replaces, items.Contains("Deletes " + name + ".part" + Unseen + FilesTexts.PartOf(name)));
        Assert.Equal(leftOut && ours && replaces, items.Contains("Deletes " + name + ".bak" + Unseen + FilesTexts.BakOf(name)));
    }

    [Fact]
    public async Task TheStickTellsNoDatesAndTheTimeOfBothCopies()
    {
        _rig.PutSize("mass0:/a.bin", 48_500_000);
        Add("a.bin", 77_800_000);

        var plan = await PlanAsync(Place.Stick);

        Assert.Equal(["Replaces a.bin · 46 MB → 74 MB"], plan.Question!.Items);
        // 200 seconds to the stick, and 100 from it first.
        Assert.Equal("It is on the PS2 already. This takes about 5 minutes" + SlowEnd, plan.Question.Body);
        Assert.Equal("It is on the PS2 already.", View(plan, 1).Body);
    }

    [Fact]
    public async Task EachAnswerTellsTheTimeOfWhatItSends()
    {
        _rig.PutSize("mass0:/a.bin", 10);
        Add("a.bin", 77_800_000);
        Add("b.bin");

        var plan = await PlanAsync(Place.Stick);

        Assert.EndsWith("This takes about 3 minutes" + SlowEnd, View(plan, 0).Body, StringComparison.Ordinal);
        Assert.DoesNotContain("takes", View(plan, 1).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANameThePs2CantTakeIsChanged()
    {
        Add("PS2BBL[05-10-2023]");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal("1 name is changed, as the PS2 can't use it.", plan.Question!.Body);
        Assert.Equal(["Renamed: PS2BBL[05-10-2023] → PS2BBL(05-10-2023)"], plan.Question.Items);
        Assert.Equal(["PS2BBL(05-10-2023)"], Paths(plan.Files));
        Assert.Null(plan.Question.Picker);
    }

    [Fact]
    public async Task AChangedNameNeverTakesAnotherFilesPlace()
    {
        // One that is there, and one of the copy that needs no change and comes after it.
        _rig.Put("hdd0:+OPL/a(1).txt");
        Add("a[1].txt");
        Add("b[1].txt");
        Add("b(1).txt");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["a(1) (2).txt", "b(1) (2).txt", "b(1).txt"], Paths(plan.Files));
        Assert.All(plan.Files, file => Assert.Null(file.Replaces));
        Assert.StartsWith("2 names are changed, as the PS2 can't use them.", plan.Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileThatAsksFirstMakesItAWarning()
    {
        Judges(path => Is(path, "OPNPS2LD.ELF") ? Asks("The PS2's start-up menu starts this file.") : null);
        Add("OPNPS2LD.ELF");
        Add("other.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal("Copy 2 items to +OPL?", plan.Question!.Title);
        Assert.Equal("1 of them is a file a PS2 program depends on: a wrong one can stop it from working.", plan.Question.Body);
        Assert.Equal(["Careful: OPNPS2LD.ELF · The PS2's start-up menu starts this file."], plan.Question.Items);
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Equal([true, false], plan.Files.Select(file => file.Confirmed));
    }

    [Fact]
    public async Task SkippingTheOneThatAsksFirstIsNoWarning()
    {
        _rig.Put("hdd0:+OPL/OPNPS2LD.ELF");
        Judges(path => Is(path, "OPNPS2LD.ELF") ? Asks("The PS2's start-up menu starts this file.") : null);
        Add("OPNPS2LD.ELF");
        Add("other.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal((CardQuestionKind.Warn, true), (View(plan, 0).Kind, View(plan, 0).CancelIsDefault));
        Assert.Equal((CardQuestionKind.Question, false), (View(plan, 1).Kind, View(plan, 1).CancelIsDefault));
        Assert.Equal(["Skips OPNPS2LD.ELF"], View(plan, 1).Items);
        Assert.Equal("1 of them is on the PS2 already.", View(plan, 1).Body);
    }

    [Fact]
    public async Task WhatThePs2KeepsIsntCopied()
    {
        const string Rescue = "The PS2 would start from this file on a USB stick, so Loadout doesn't make it.";
        Judges(path => Is(path, "RESCUE.ELF") || Is(path, "BOOT/") ? Never(Rescue) : null);
        Add("RESCUE.ELF");
        Add("other.bin");
        Add("in.bin", 10, AddFolder("BOOT"));

        var plan = await PlanAsync(Place.Stick);

        Assert.Equal("2 can't be copied.", plan.Question!.Body);
        // The folder is named once, with nothing of what is in it.
        Assert.Equal(["RESCUE.ELF · " + Rescue, "BOOT · " + Rescue], NotCopied(plan));
        Assert.Equal(["other.bin"], Paths(plan.Files));
        Assert.Empty(plan.Folders);
        Assert.Equal((CardQuestionKind.Question, false), (plan.Question.Kind, plan.Question.CancelIsDefault));
    }

    [Theory]
    [InlineData(uint.MaxValue - 1L, false)]
    [InlineData(uint.MaxValue, true)]
    [InlineData(1L << 32, true)]
    public async Task AFileOfFourGigabytesIsntCopied(long size, bool refused)
    {
        RoomIn("hdd0:+OPL", 32L << 30);
        Add("movie.mkv", size);
        Add("other.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(refused ? ["movie.mkv · The PS2 takes files under 4 GB."] : [], NotCopied(plan));
        Assert.Equal(refused ? 1 : 2, plan.Files.Count);
    }

    [Fact]
    public async Task AFileNeverGoesOntoAFolderNorAFolderOntoAFile()
    {
        _rig.Folder("hdd0:+OPL/Videos");
        _rig.Put("hdd0:+OPL/CFG");
        Add("Videos");
        Add("a.cfg", 10, AddFolder("CFG"));
        Add("other.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["Videos · A folder of that name is there.", "CFG · A file of that name is there."], NotCopied(plan));
        Assert.Equal(["other.bin"], Paths(plan.Files));
        Assert.Empty(plan.Folders);
    }

    [Fact]
    public async Task APathPast255BytesIsntCopied()
    {
        // "hdd0:+OPL/" and these four with a slash each are 241.
        var at = -1;
        foreach (var name in new[] { new string('a', 59), new string('b', 59), new string('c', 59), new string('d', 50) })
        {
            at = AddFolder(name, at);
        }

        Add(new string('e', 14), 10, at);
        Add(new string('f', 15), 10, at);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(255, CopyRig.Opl.PathOf(plan.Files.Single().Inner).Length);
        Assert.Equal(
            [new string('a', 59) + "\\" + new string('b', 59) + "\\…\\" + new string('f', 15) + " · Its path is too long for the PS2."], NotCopied(plan));
    }

    [Fact]
    public async Task AnOddlyNamedFolderOfThePs2IsCopiedInto()
    {
        _rig.Folder("hdd0:+OPL/A%5B1%5D");
        Add("x.bin");

        var plan = await PlanAsync(CopyRig.Opl, "A%5B1%5D");

        Assert.Equal(["A%5B1%5D/x.bin"], Paths(plan.Files));
        Assert.Equal("x.bin", _rig.Bay.ClassesRequests.Single().Single());
        Assert.Null(plan.Question);
    }

    [Fact]
    public async Task WhatThisPcCouldntReadIsNotCopied()
    {
        var cfg = AddFolder("CFG");
        Add("a.cfg", 10, cfg);
        _leftOut.Add(new PcLeftOut(cfg, "Backup", LinkReason));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["CFG\\Backup · " + LinkReason], NotCopied(plan));
        Assert.Equal("1 can't be copied.", plan.Question!.Body);
        Assert.Equal("Copy CFG to +OPL?", plan.Question.Title);
    }

    [Fact]
    public async Task ANewFolderThatAsksFirstOrIsRenamedAsks()
    {
        Judges(path => path.EndsWith("/APPS/", StringComparison.Ordinal) ? Asks("OPL starts programs from this folder.") : null);
        AddFolder("APPS");

        var plan = await PlanAsync(CopyRig.Opl);
        Assert.Equal(["Careful: APPS · OPL starts programs from this folder."], plan.Question!.Items);
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.True(plan.Folders.Single().Confirmed);

        _items.Clear();
        AddFolder("CFG[1]");
        plan = await PlanAsync(CopyRig.Opl);
        Assert.Equal(["Renamed: CFG[1] → CFG(1)"], plan.Question!.Items);
        Assert.StartsWith("1 name is changed", plan.Question.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatCantBeReadIsCountedInTheTitleAndNotInAFolderLeftOut()
    {
        _rig.Put("hdd0:+OPL/CFG");
        var cfg = AddFolder("CFG");
        Add("other.bin");
        _leftOut.Add(new PcLeftOut(cfg, "Backup", LinkReason));
        _leftOut.Add(new PcLeftOut(-1, "Link", LinkReason));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal("Copy 3 items to +OPL?", plan.Question!.Title);
        Assert.Equal(["CFG · A file of that name is there.", "Link · " + LinkReason], NotCopied(plan));
        Assert.StartsWith("2 can't be copied.", plan.Question.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMergedFolderIsNamedOnce()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/b.cfg");
        _rig.Put("hdd0:+OPL/CFG/deep/c.cfg");
        _rig.Put("hdd0:+OPL/CFG/mine.cfg");
        var cfg = AddFolder("cfg");
        Add("a.cfg", 10, cfg);
        Add("b.cfg", 10, cfg);
        Add("new.cfg", 10, cfg);
        Add("c.cfg", 10, AddFolder("deep", cfg));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["Replaces 3 files in CFG"], plan.Question!.Items);
        Assert.Equal("3 of its files are on the PS2 already.", plan.Question.Body);
        Assert.Equal(["Skips 3 files in CFG"], View(plan, 1).Items);
        // Under the PS2's spelling, and no folder made that is there.
        Assert.Empty(plan.Folders);
        Assert.Equal(["CFG/a.cfg", "CFG/b.cfg", "CFG/new.cfg", "CFG/deep/c.cfg"], Paths(plan.Files));
        Assert.Equal(["", "CFG", "CFG/deep"], plan.Listed.Select(folder => folder.Inner));
        Assert.Contains(_told, news => news is { Kind: CardNewsKind.Busy, Headline: "Counting what's in deep" });
    }

    // ---- All of them ----

    [Fact]
    public async Task TheWholeMixIsOneQuestionInTheSpecsOrder()
    {
        _rig.PutSize("mass0:/APPS/BOOT.ELF", 1_258_291);
        _rig.PutSize("mass0:/APPS/OPNPS2LD.ELF", 1_048_576);
        _rig.PutSize("mass0:/APPS/CFG/a.cfg", 10);
        _rig.PutSize("mass0:/APPS/CFG/b.cfg", 10);
        Judges(path => Is(path, "OPNPS2LD.ELF") ? Asks("The PS2's start-up menu starts this file.") : Is(path, "RESCUE.ELF") ? Never("No.") : null);
        Add("RESCUE.ELF");
        Add("PS2BBL[1]");
        Add("OPNPS2LD.ELF", 2_097_152);
        Add("BOOT.ELF", 1_363_149);
        var cfg = AddFolder("CFG");
        Add("a.cfg", 10, cfg);
        Add("b.cfg", 10, cfg);
        Add("new.bin", 77_800_000);

        var plan = await PlanAsync(Place.Stick, "APPS");

        Assert.Equal("Copy 6 items to APPS on the USB stick?", plan.Question!.Title);
        Assert.Equal(
            "4 of the files are on the PS2 already. 1 name is changed, as the PS2 can't use it. 1 of them is a file a PS2 program depends on: "
            + "a wrong one can stop it from working. 1 can't be copied. This takes about 4 minutes" + SlowEnd,
            plan.Question.Body);
        Assert.Equal(
            [
                "Replaces OPNPS2LD.ELF · 1 MB → 2 MB",
                "Replaces BOOT.ELF · 1.2 MB → 1.3 MB",
                "Replaces 2 files in CFG",
                "Careful: OPNPS2LD.ELF · The PS2's start-up menu starts this file.",
                "Renamed: PS2BBL[1] → PS2BBL(1)",
                "Not copied: RESCUE.ELF · No.",
            ],
            plan.Question.Items);
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Equal(["Replace them (the old ones are kept, on the PS2 and on this PC)", "Skip them"], plan.Question.Picker!.Options);
        Assert.Equal(["APPS/OPNPS2LD.ELF"], Paths(plan.Files.Where(file => file.Confirmed)));

        // The question shows what its first option shows.
        var first = View(plan, 0);
        Assert.Equal((plan.Question.Body, plan.Question.Note, plan.Question.Kind), (first.Body, first.Note, first.Kind));
        Assert.Equal(plan.Question.Items, first.Items);
    }

    [Fact]
    public async Task WhenNothingCanBeCopiedItIsAMessage()
    {
        Judges(_ => Never("Another system lives here, and Loadout leaves it alone."));
        Add("a.bin");
        Add("b.bin", 10, AddFolder("CFG"));
        _leftOut.Add(new PcLeftOut(-1, "Backup", LinkReason));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        Assert.Equal(("Nothing can be copied here", string.Empty, "OK"), (plan.Question!.Title, plan.Question.Confirm, plan.Question.Cancel));
        Assert.Equal(3, plan.Question.Items.Count);
        Assert.Equal(3, NotCopied(plan).Length);
        Assert.Null(plan.Question.Picker);
        Assert.Empty(plan.Files);
        Assert.Empty(plan.Folders);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPlaceSpace);
    }

    [Fact]
    public async Task AFolderLeftWithNothingOfItsOwnIsntMade()
    {
        var videos = AddFolder("Videos");
        Add("movie.mkv", 1L << 33, AddFolder("deep", videos));
        AddFolder("empty", videos);

        var plan = await PlanAsync(CopyRig.Opl);

        // The empty folder is copied as it is; the one that held only the film isn't.
        Assert.Equal(["Videos", "Videos/empty"], Paths(plan.Folders));

        _items.RemoveAt(_items.Count - 1);
        var nothing = await PlanAsync(CopyRig.Opl);
        Assert.Equal("Nothing can be copied here", nothing.Question!.Title);
        Assert.Empty(nothing.Folders);
    }

    // ---- X.part and X.bak beside X ----

    [Fact]
    public async Task ThePartBesideItsFileIsntCopiedAndTheBakGoesWithANewFile()
    {
        Add("BOOT.ELF.bak");
        Add("BOOT.ELF.part");
        Add("BOOT.ELF");
        Add("alone.part");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["BOOT.ELF.bak", "BOOT.ELF", "alone.part"], Paths(plan.Files));
        Assert.Equal(["BOOT.ELF.part · This name is needed for copying BOOT.ELF."], NotCopied(plan));
    }

    [Fact]
    public async Task TheBakBesideAFileThatReplacesOneIsntCopied()
    {
        _rig.Put("hdd0:+OPL/BOOT.ELF");
        _rig.Put("hdd0:+OPL/BOOT.ELF.bak");
        Add("BOOT.ELF.bak");
        Add("BOOT.ELF");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["BOOT.ELF"], Paths(plan.Files));
        Assert.Equal(["BOOT.ELF.bak · The PS2 keeps the old BOOT.ELF under this name."], NotCopied(plan));
    }

    [Fact]
    public async Task AFileOfThePs2ThatGoesForAnotherIsTold()
    {
        _rig.Put("hdd0:+OPL/film.mkv.part");
        _rig.Put("hdd0:+OPL/film.mkv.bak");
        Add("film.mkv");

        // The .bak of a new file stays.
        var plan = await PlanAsync(CopyRig.Opl);
        Assert.Equal(["Deletes film.mkv.part · This name is needed for copying film.mkv. This PC keeps a copy first."], plan.Question!.Items);
        Assert.Equal(string.Empty, plan.Question.Body);
        Assert.StartsWith("This PC's copy goes to ", plan.Question.Note, StringComparison.Ordinal);
        Assert.Equal((CardQuestionKind.Question, false), (plan.Question.Kind, plan.Question.CancelIsDefault));

        // Those in a folder added are counted by it.
        _items.Clear();
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/a.cfg.part");
        _rig.Put("hdd0:+OPL/CFG/a.cfg.bak");
        _rig.Put("hdd0:+OPL/CFG/new.cfg.part");
        var cfg = AddFolder("CFG");
        Add("a.cfg", 10, cfg);
        Add("new.cfg", 10, cfg);
        plan = await PlanAsync(CopyRig.Opl);
        Assert.Equal(
            ["Replaces 1 file in CFG", "Deletes 2 .part files in CFG \u00B7 This PC keeps a copy first.", "Deletes 1 older .bak file in CFG"], plan.Question!.Items);
        Assert.Equal(["Skips 1 file in CFG", "Deletes 1 .part file in CFG \u00B7 This PC keeps a copy first."], View(plan, 1).Items);
        Assert.StartsWith("This PC's copies go to ", plan.Question.Note, StringComparison.Ordinal);
        Assert.StartsWith("This PC's copy goes to ", View(plan, 1).Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyAFileThatIsSentTakesTheNamesBesideIt()
    {
        Judges(path => Is(path, "BOOT.ELF") ? Never("No.") : null);
        Add("BOOT.ELF");
        Add("BOOT.ELF.part");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["BOOT.ELF.part"], Paths(plan.Files));
        Assert.Equal(["BOOT.ELF · No."], NotCopied(plan));
    }

    [Fact]
    public async Task ThePartOfAPartThatIsntSentGoes()
    {
        Add("a.part.part");
        Add("a.part");
        Add("a");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["a.part.part", "a"], Paths(plan.Files));
        Assert.Equal(["a.part · This name is needed for copying a."], NotCopied(plan));
    }

    // Each would go with the one before it, were it there already.
    [Fact]
    public async Task ARestoreSendsEachPartAfterTheFileBesideIt()
    {
        Add("a.part.part");
        Add("a.part");
        Add("a");
        _kept = [];

        Assert.Equal(["a", "a.part", "a.part.part"], Paths((await PlanAsync(CopyRig.Opl)).Files));
    }

    [Fact]
    public async Task OnTheStickTheNamesMeetInAnyCase()
    {
        Add("Boot.elf");
        Add("BOOT.ELF.PART");

        Assert.Equal(["Boot.elf"], Paths((await PlanAsync(Place.Stick)).Files));

        // On the hard disk they are two names.
        Assert.Equal(["Boot.elf", "BOOT.ELF.PART"], Paths((await PlanAsync(CopyRig.Opl)).Files));
    }

    [Theory]
    [InlineData("a.bin.part", false, true, true)]
    [InlineData("a.bin.part", true, true, true)]
    [InlineData("a.bin.bak", true, true, true)]
    [InlineData("a.bin.bak", false, true, false)]
    [InlineData("a.bin.part", false, false, true)]
    [InlineData("a.bin.bak", true, false, true)]
    [InlineData("a.bin.bak", false, false, false)]
    public async Task AFolderWithANameThePs2NeedsStopsTheFile(string folder, bool replaces, bool onPs2, bool refused)
    {
        if (replaces)
        {
            _rig.Put("hdd0:+OPL/a.bin");
        }

        if (onPs2)
        {
            _rig.Folder("hdd0:+OPL/" + folder);
        }
        else
        {
            AddFolder(folder);
        }

        Add("a.bin");
        Add("other.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(refused ? ["other.bin"] : ["a.bin", "other.bin"], Paths(plan.Files));
        Assert.Equal(refused ? ["a.bin · A folder named " + folder + " is in the way."] : [], NotCopied(plan));
    }

    // ---- Memory cards ----

    // Of a new folder in the card's top folder alone, which is what the PS2's browser lists: not of a save, of a folder that is there already or of one in another.
    [Theory]
    [InlineData("NEW", "a.txt", "", true)]
    [InlineData("NEW", null, "", true)]
    [InlineData("NEW", "icon.sys", "", false)]
    [InlineData("MINE", "a.txt", "", false)]
    [InlineData("NEW", "a.txt", "MINE", false)]
    [InlineData(null, "a.txt", "", false)]
    public async Task AFolderThatIsNoSaveIsSaidToLookCorrupted(string? folder, string? file, string into, bool said)
    {
        Card().WithFolder("MINE");
        var add = folder is null ? -1 : AddFolder(folder);
        if (file is not null)
        {
            Add(file, 10, add);
        }

        var plan = await PlanAsync(Place.Card(0), into, CardContext("MINE/x.txt"));

        Assert.Equal(said, plan.Question!.Body.Contains("The PS2's browser shows a folder that is no save as Corrupted Data; the files in it are fine.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACardAlwaysAsksAndEveryItemIsConfirmed()
    {
        Card().WithFolder("MINE");
        Add("a.txt", 10, AddFolder("MINE"));
        Add("b.txt", 10, AddFolder("NEW"));

        var plan = await PlanAsync(Place.Card(0), context: CardContext("MINE/x.txt"));

        Assert.Equal("Copy 2 items to memory card 1?", plan.Question!.Title);
        Assert.Equal(
            "The PS2's browser shows a folder that is no save as Corrupted Data; the files in it are fine. Leave the card in the PS2, and the PS2 on, until it's done.",
            plan.Question.Body);
        // The card's own question is asked of all, so no item is told apart by it.
        Assert.Empty(plan.Question.Items);

        // Nothing there goes: no triangle, though Enter still cancels.
        Assert.Equal((CardQuestionKind.Question, true), (plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Equal(["NEW"], Paths(plan.Folders));
        Assert.Equal(["MINE/a.txt", "NEW/b.txt"], Paths(plan.Files));
        Assert.All(plan.Folders.Concat(plan.Files), entry => Assert.True(entry.Confirmed));
    }

    [Fact]
    public async Task SavesAndOwnedFoldersOfACardAreLeftOut()
    {
        Card().WithFolder("BASLUS-20675").WithFile("BASLUS-20675/icon.sys", [1]).WithFolder("SNEAKY").WithFile("SNEAKY/icon.sys", [1]).WithFolder("MINE").WithFolder("OPL");
        foreach (var name in new[] { "BASLUS-20675", "SNEAKY", "OPL", "MINE", "SYS-CONF" })
        {
            Add("a.txt", 10, AddFolder(name));
        }

        // A save of another card, added as a folder.
        Add("icon.sys", 10, AddFolder("BESLES-1"));

        // The page's read didn't know that SNEAKY holds a save: a folder is listed before it is judged.
        var plan = await PlanAsync(Place.Card(0), context: CardContext("BASLUS-20675/icon.sys", "OPL/conf_opl.cfg", "MINE/x.txt"));

        const string Saves = "Saves are added on the Memory cards tab.";
        Assert.Equal(
            [
                "BASLUS-20675 · " + Saves,
                "SNEAKY · " + Saves,
                "OPL · OPL keeps its settings in this folder. The OPL's settings tab changes them.",
                "SYS-CONF · FreeMcBoot keeps its settings and drivers in this folder, so Loadout leaves it as it is.",
                "BESLES-1 · " + Saves,
            ],
            NotCopied(plan));
        Assert.Equal(["MINE/a.txt"], Paths(plan.Files));
        Assert.Empty(plan.Folders);
    }

    [Theory]
    [InlineData("BASLUS-20675")]
    [InlineData("BASLUS-20675/sub")]
    public async Task NothingIsAddedInsideASaveOnACard(string inner)
    {
        Card().WithFolder("BASLUS-20675").WithFile("BASLUS-20675/icon.sys", [1]).WithFolder("BASLUS-20675/sub");
        Add("a.txt");

        // The page's read knows nothing of the card.
        var plan = await PlanAsync(Place.Card(0), inner);

        Assert.Equal(inner, plan.Into.Inner);
        Assert.Equal("Nothing can be copied here", plan.Question!.Title);
        Assert.Equal(["a.txt · Saves are added on the Memory cards tab."], NotCopied(plan));
    }

    [Fact]
    public async Task AnOpenFolderOfACardDoesntBecomeASave()
    {
        Card().WithFolder("MINE").WithFolder("MINE/sub");
        Add("ICON.SYS");
        Add("a.txt");

        Assert.Equal(
            ["ICON.SYS · Saves are added on the Memory cards tab.", "a.txt · Saves are added on the Memory cards tab."],
            NotCopied(await PlanAsync(Place.Card(0), "MINE", CardContext("MINE/x.txt"))));

        // Deeper it makes none.
        Assert.Equal(["MINE/sub/ICON.SYS", "MINE/sub/a.txt"], Paths((await PlanAsync(Place.Card(0), "MINE/sub", CardContext("MINE/x.txt"))).Files));
    }

    [Fact]
    public async Task OnACardAllIsConfirmedWhateverTheVerdict()
    {
        Card().AsksAll = false;
        Add("b.txt", 10, AddFolder("NEW"));

        var plan = await PlanAsync(Place.Card(0));

        Assert.Equal(["NEW", "NEW/b.txt"], Paths(plan.Folders.Concat(plan.Files)));
        Assert.All(plan.Folders.Concat(plan.Files), entry => Assert.True(entry.Confirmed));
    }

    [Fact]
    public async Task ACardsOwnAsksFirstIsStillNamed()
    {
        Card().Places = at => at == "boot.elf" ? (BayPathClass.Confirm, "The PS2's start-up menu starts this file.") : (BayPathClass.Free, string.Empty);
        Add("boot.elf");
        Add("b.txt");

        var plan = await PlanAsync(Place.Card(0));

        Assert.Equal(["Careful: boot.elf · The PS2's start-up menu starts this file."], plan.Question!.Items);
        Assert.StartsWith("1 of them is a file a PS2 program depends on: a wrong one can stop it from working. Leave the card in the PS2", plan.Question.Body, StringComparison.Ordinal);
    }

    // ---- The old files ----

    [Fact]
    public async Task OldFilesOfAGigabyteBringThreeOptions()
    {
        _rig.PutSize("hdd0:+OPL/a.bin", (1L << 30) - 10);
        _rig.PutSize("hdd0:+OPL/b.bin", 10);
        Add("a.bin");
        Add("b.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.ReplaceOnly, OnPs2Already.Skip], plan.Answers);
        Assert.Equal(
            [
                "Replace them, and copy the old ones to this PC first (1 GB, about 6 minutes more)",
                "Replace them (the old ones are kept only on the PS2)",
                "Skip them",
            ],
            plan.Question!.Picker!.Options);
        Assert.Equal(0, plan.Question.Picker.Selected);
        Assert.EndsWith("This takes about 6 minutes.", View(plan, 0).Body, StringComparison.Ordinal);
        Assert.DoesNotContain("takes", View(plan, 1).Body, StringComparison.Ordinal);
        Assert.Equal(View(plan, 0).Items, View(plan, 1).Items);
        Assert.Equal(string.Empty, View(plan, 1).Note);
        Assert.Empty(plan.OldFirst(OnPs2Already.ReplaceOnly));
        Assert.Equal(2, plan.Sent(OnPs2Already.ReplaceOnly).Count());

        // A byte less, and they are always copied.
        _rig.PutSize("hdd0:+OPL/b.bin", 9);
        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip], (await PlanAsync(CopyRig.Opl)).Answers);
    }

    [Theory]
    [InlineData(300, 3)]
    [InlineData(250, 2)]
    public async Task OnTheStickTenMinutesOfOldFilesDo(int megabytes, int options)
    {
        _rig.PutSize("mass0:/a.bin", megabytes * 1024L * 1024);
        Add("a.bin");

        var plan = await PlanAsync(Place.Stick);

        Assert.Equal(options, plan.Answers.Count);
        if (options == 3)
        {
            Assert.Equal("Replace it, and copy the old one to this PC first (300 MB, about 10 minutes more)", plan.Question!.Picker!.Options[0]);
            Assert.Equal("Replace it (the old one is kept only on the PS2)", plan.Question.Picker.Options[1]);
        }
    }

    [Theory]
    [InlineData("hdd0:+OPL", "", "VMC", "card.bin", 2)]
    [InlineData("hdd0:+OPL", "", "vmc", "card.BIN", 2)]
    [InlineData("hdd0:__common", "OPL", "VMC", "card.bin", 2)]
    [InlineData("mass0:", "", "VMC", "card.bin", 2)]
    [InlineData("hdd0:+OPL", "", "VMC", "notes.txt", 2)]
    [InlineData("hdd0:+OPL", "", "saves", "Mcd001.ps2", 2)]
    [InlineData("hdd0:+OPL", "", "saves", "Mcd001.ps2.bak", 2)]
    [InlineData("mass0:", "POPS", "Crash", "SLOT0.VMC", 2)]
    [InlineData("mass0:", "", "saves", "ff.psu", 2)]
    [InlineData("hdd0:+OPL", "", "DVD", "card.bin", 3)]
    public async Task ACardOrASaveIsAlwaysCopiedFirst(string root, string inner, string folder, string name, int options)
    {
        var into = root + (inner.Length == 0 ? string.Empty : "/" + inner);
        _rig.PutSize(into + "/" + folder + "/" + name, 10);
        _rig.PutSize(into + "/big.iso", 2L << 30);
        Add("big.iso");
        Add(name, 10, AddFolder(folder));

        Assert.Equal(options, (await PlanAsync(Place.Of(root + "/")!.Value.Place, inner)).Answers.Count);
    }

    [Fact]
    public async Task AnOldFileOfFourGigabytesGoesWithoutACopyAndTheOthersAreCopiedFirst()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv", 5L << 30);
        _rig.PutSize("hdd0:+OPL/small.bin", 5000);
        Add("film.mkv");
        Add("small.bin");

        // What small.bin's copy takes on this PC's drive, and not a byte for the film.
        _pcFree = 8192;

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip], plan.Answers);
        Assert.Equal(
            ["Replace them (the old ones are kept on the PS2, and 1 of them on this PC)", "Skip them"], plan.Question!.Picker!.Options);
        Assert.Equal(0, plan.Question.Picker.Selected);
        Assert.Equal(
            "2 of them are on the PS2 already. This PC can't keep a copy of the old film.mkv, as it is 4 GB or more.", plan.Question.Body);
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Equal(["small.bin"], Paths(plan.OldFirst(plan.Choice(FileAnswer.Yes))));
        Assert.Equal(["film.mkv", "small.bin"], Paths(plan.Sent(plan.Choice(FileAnswer.Yes))));
        Assert.StartsWith("This PC's copy goes to ", plan.Question.Note, StringComparison.Ordinal);
        Assert.True(View(plan, 0).CanConfirm);

        // Nothing goes without a copy where they are skipped.
        Assert.Equal((CardQuestionKind.Question, false, "2 of them are on the PS2 already."), (View(plan, 1).Kind, View(plan, 1).CancelIsDefault, View(plan, 1).Body));

        _pcFree = 8191;
        Assert.StartsWith(
            "Loadout copies the files it replaces to this PC first. That needs 8 KB,", (await PlanAsync(CopyRig.Opl)).Refusal!.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryOldFileOfFourGigabytesIsNamed()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv", 5L << 30);
        _rig.PutSize("hdd0:+OPL/CFG/other.mkv", uint.MaxValue);
        _rig.PutSize("hdd0:+OPL/big.iso", 2L << 30);
        _rig.PutSize("hdd0:+OPL/small.bin", 10);
        Add("film.mkv");
        Add("other.mkv", 10, AddFolder("CFG"));
        Add("big.iso");
        Add("small.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        // The room and the time are those of what is copied: 2 GB, not 10.
        var time = TransferTime.Words(_rig.Time.Of(TransferWay.FromHardDisk, (2L << 30) + 10, 2));
        Assert.Equal(
            [
                "Replace them, and copy the other old ones to this PC first (2 GB, " + time + " more)",
                "Replace them (the old ones are kept only on the PS2)",
                "Skip them",
            ],
            plan.Question!.Picker!.Options);
        foreach (var option in new[] { 0, 1 })
        {
            Assert.Contains("This PC can't keep a copy of 2 old files, as they are 4 GB or more.", View(plan, option).Body, StringComparison.Ordinal);
            Assert.Equal(
                ["Without a copy on this PC: film.mkv", "Without a copy on this PC: CFG\\other.mkv"],
                View(plan, option).Items.Where(item => item.StartsWith("Without", StringComparison.Ordinal)));
            Assert.Equal((CardQuestionKind.Warn, true), (View(plan, option).Kind, View(plan, option).CancelIsDefault));
        }

        Assert.EndsWith("This takes " + time + ".", View(plan, 0).Body, StringComparison.Ordinal);
        Assert.DoesNotContain(View(plan, 2).Items, item => item.StartsWith("Without", StringComparison.Ordinal));
        Assert.Equal((CardQuestionKind.Question, false), (View(plan, 2).Kind, View(plan, 2).CancelIsDefault));

        _rig.PutSize("hdd0:+OPL/big.iso", 20);
        Assert.Equal("Replace them (the old ones are kept on the PS2, and 2 of them on this PC)", (await PlanAsync(CopyRig.Opl)).Question!.Picker!.Options[0]);
    }

    [Fact]
    public async Task WhereOnlySuchFilesAreReplacedNoCopyIsOffered()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv", 5L << 30);
        Add("film.mkv");
        _pcFree = 0;

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal([OnPs2Already.ReplaceOnly, OnPs2Already.Skip], plan.Answers);
        Assert.Equal("Replace it (the old one is kept only on the PS2)", plan.Question!.Picker!.Options[0]);
        Assert.Equal(["Replaces film.mkv · 4 GB or more of 20 Nov 2026 → 10 bytes of 26 Nov 2026"], plan.Question.Items);
        Assert.Equal("It is on the PS2 already. This PC can't keep a copy of the old film.mkv, as it is 4 GB or more.", plan.Question.Body);
        Assert.Equal((CardQuestionKind.Warn, true, string.Empty), (plan.Question.Kind, plan.Question.CancelIsDefault, plan.Question.Note));
        Assert.Equal((CardQuestionKind.Question, false, string.Empty), (View(plan, 1).Kind, View(plan, 1).CancelIsDefault, View(plan, 1).Note));
        Assert.True(View(plan, 0).CanConfirm);
        Assert.Empty(plan.OldFirst(plan.Choice(FileAnswer.Yes)));
    }

    [Fact]
    public async Task BesideASaveSuchAFileIsntReplaced()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv", 5L << 30);
        _rig.PutSize("hdd0:+OPL/VMC/card.bin", 8 << 20);
        Add("film.mkv");
        Add("card.bin", 8 << 20, AddFolder("VMC"));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip], plan.Answers);
        Assert.Equal(["film.mkv · The one there is 4 GB or more, so this PC can't keep a copy of it."], NotCopied(plan));
        Assert.Equal(["VMC/card.bin"], Paths(plan.OldFirst(OnPs2Already.ReplaceWithCopy)));
    }

    // ---- Room ----

    [Fact]
    public async Task WithoutRoomNothingIsAsked()
    {
        _rig.Bay.PlaceSpaces["mass0:/"] = _rig.Bay.PlaceSpaces["mass0:/"] with { Free = 1_181_116_006 };
        Add("[a].bin", 1_503_238_553);
        Add("b.bin");

        var plan = await PlanAsync(Place.Stick);

        Assert.Null(plan.Question);
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "There isn't room on the USB stick", "These need 1.4 GB, and 1.1 GB is free there. Nothing was copied."),
            plan.Refusal!.News);
    }

    // A copy cut short, as by the stick or card pulled out, leaves its .part: the next copy of the file takes its place.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRoomOfAnOlderPartIsTheFilesOwn(bool ours)
    {
        _rig.Bay.PlaceSpaces["mass0:/"] = _rig.Bay.PlaceSpaces["mass0:/"] with { Free = 2 << 20 };
        _unfinished = ours ? new UnfinishedParts(Place.Stick, ["film.mkv"], []) : null;
        Add("film.mkv", 6 << 20);
        Assert.NotNull((await PlanAsync(Place.Stick)).Refusal);

        _rig.PutSize("mass0:/film.mkv.part", 5 << 20);
        var plan = await PlanAsync(Place.Stick);

        Assert.Null(plan.Refusal);
        Assert.Equal((5L << 20, ours), (Assert.Single(plan.Files).OldPart, plan.Files[0].PartIsOurs));
    }

    [Fact]
    public async Task OplsPartitionKeepsLoadoutBaysRoom()
    {
        var bay = BayInApps();
        _setup = _setup with { Apps = [bay with { Files = [new PsAppFile(bay.ElfPath, 3_604_480)] }] };
        var kept = AppInstaller.LoadoutBayUpdateRoom(_setup.Apps);
        Assert.True(kept > 3_604_480);
        var free = kept + (100 << 10);
        RoomIn("hdd0:+OPL", free);
        Add("a.bin", 200 << 10);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error, "There isn't room in +OPL",
                "This needs 216 KB. +OPL has " + FileSize.Text(free) + " free, and Loadout keeps " + FileSize.Text(kept) + " of it for Loadout Bay's updates. "
                + "Nothing was copied. To make room, delete memory cards no game uses, or apps."),
            plan.Refusal!.News);
        Assert.Equal((CopyRig.Opl, 216L << 10), (plan.Refusal.Full, plan.Refusal.Wanted));

        // In a question that can still skip it, the note says so too.
        _rig.PutSize("hdd0:+OPL/a.bin", 10);
        Add("new.bin");
        Assert.Equal(
            "There isn't room in +OPL for this: it needs 232 KB. +OPL has " + FileSize.Text(free) + " free, and Loadout keeps " + FileSize.Text(kept)
            + " of it for Loadout Bay's updates.",
            View(await PlanAsync(CopyRig.Opl), 0).Note);

        // The same room in another partition does.
        _items.RemoveAt(1);
        RoomIn("hdd0:+FILES", free);
        plan = await PlanAsync(new Place(PlaceKind.Partition, "+FILES"));
        Assert.Null(plan.Refusal);
        Assert.Single(plan.Files);
    }

    [Fact]
    public async Task ACardCountsTheSecondCopyItMakes()
    {
        var free = Card().FreeKb * 1024L;
        Add("a.bin", free - (200 * 1024));

        Assert.Equal("There isn't room on memory card 1", (await PlanAsync(Place.Card(0))).Refusal!.News.Headline);

        _items.Clear();
        Add("a.bin", free / 3);
        var plan = await PlanAsync(Place.Card(0));
        Assert.Null(plan.Refusal);
        Assert.Single(plan.Files);
    }

    [Fact]
    public async Task ACardCountsWhatItsFolderHolds()
    {
        // A folder's entries lie two to a KB, so the .part takes one of its own in an empty folder, and none in one of one file.
        FakeCard Filled(int kb) => Card().WithFolder("MINE").WithFile("MINE/1", [1]).WithFile("filler", new byte[kb * 1024]);
        var card = Filled(1).FreeKb % 2 == 1 ? Filled(1) : Filled(2);
        int Need(int kb, int holds) =>
            SetupSaver.CardNeedKb(0, new Dictionary<string, int> { ["mc0:/MINE"] = holds }, [new SetupSaver.CardWrite("mc0:/MINE", kb * 1024L, null, null)]);
        var fits = (card.FreeKb - 1) / 2;
        Assert.Equal((card.FreeKb, card.FreeKb + 1), (Need(fits, 1), Need(fits, 0)));
        var folder = AddFolder("MINE");
        Add("a.bin", fits * 1024L, folder);

        Assert.Null((await PlanAsync(Place.Card(0))).Refusal);

        _items.RemoveAt(1);
        Add("a.bin", (fits * 1024L) + 1, folder);
        Assert.NotNull((await PlanAsync(Place.Card(0))).Refusal);
    }

    [Fact]
    public async Task WhereOnlySkippingFitsTheReplaceIsOff()
    {
        RoomIn("hdd0:+OPL", 5 << 20);
        _rig.PutSize("hdd0:+OPL/a.bin", 10);
        Add("a.bin", 10 << 20);
        Add("new.bin", 1 << 20);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        var replace = View(plan, 0);
        Assert.Equal((false, true), (replace.CanConfirm, replace.NoteWarns));
        Assert.Equal("There isn't room in +OPL for this: it needs 11 MB, and 5 MB is free there.", replace.Note);
        Assert.Equal((true, string.Empty), (View(plan, 1).CanConfirm, View(plan, 1).Note));

        // With nothing left once it is skipped, it is refused, and says why a replace needs so much.
        _items.RemoveAt(1);
        Assert.Equal(
            "This needs 10 MB, and 5 MB is free there. Nothing was copied. The old files stay on the PS2 too, so they need room as well. "
                + "To make room, delete memory cards no game uses, or apps.",
            (await PlanAsync(CopyRig.Opl)).Refusal!.News.Detail);
    }

    [Fact]
    public async Task TheOldFilesNeedRoomOnThisPc()
    {
        _pcFree = 1 << 20;
        _rig.PutSize("hdd0:+OPL/a.bin", 3 << 20);
        Add("a.bin");
        Add("new.bin");
        var drive = "this PC's drive " + Path.GetPathRoot(_root)![..2];

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal("There isn't room on " + drive + " for this PC's copy: it needs 3 MB, and 1 MB is free there.", View(plan, 0).Note);
        Assert.Equal((false, true), (View(plan, 0).CanConfirm, View(plan, 0).NoteWarns));
        Assert.True(View(plan, 1).CanConfirm);

        _items.RemoveAt(1);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error, "There isn't room on " + drive,
                "Loadout copies the files it replaces to this PC first. That needs 3 MB, and 1 MB is free there. Nothing was copied. Make room there, or choose another files backups folder in Settings."),
            (await PlanAsync(CopyRig.Opl)).Refusal!.News);

        // From a gigabyte on they may go without that copy; and a drive Windows tells nothing of is no reason.
        _rig.PutSize("hdd0:+OPL/a.bin", 1L << 30);
        plan = await PlanAsync(CopyRig.Opl);
        Assert.Equal([false, true, true], Enumerable.Range(0, 3).Select(option => View(plan, option).CanConfirm));
        _pcFree = null;
        Assert.True(View(await PlanAsync(CopyRig.Opl), 0).CanConfirm);
    }

    // ---- The last way to start Loadout Bay ----

    [Fact]
    public async Task ASettingsFileThatTakesTheLastWayToLoadoutBayIsRefused()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(FreeHdBootCnf);
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        Judges(path => Is(path, "FREEHDB.CNF") ? Asks("A launcher reads its settings from this file.") : null);
        AddText("FREEHDB.CNF", MenuText("OPL|" + OplItem));
        Add("other.bin");

        var plan = await PlanAsync(Sysconf, "FMCB");

        Assert.Equal(["FREEHDB.CNF · " + LastWay], NotCopied(plan));
        Assert.Equal(["FMCB/other.bin"], Paths(plan.Files));

        // One that keeps the way goes, after the other files, with the very bytes that were judged.
        _items.Clear();
        var keeps = MenuText("Loadout Bay|" + BayItem, "OPL|" + OplItem);
        AddText("FREEHDB.CNF", keeps);
        Add("other.bin");
        plan = await PlanAsync(Sysconf, "FMCB");
        Assert.Empty(NotCopied(plan));
        Assert.Equal(["FMCB/other.bin", "FMCB/FREEHDB.CNF"], Paths(plan.Files));
        Assert.Equal(Latin1(keeps), plan.Files[1].Judged);
        Assert.True(plan.Files[1].Confirmed);
        Assert.Null(plan.Files[0].Judged);

        // One that can't be read isn't judged, and so not sent.
        File.Delete(_items[0].Path);
        plan = await PlanAsync(Sysconf, "FMCB");
        Assert.Equal(["FREEHDB.CNF · It isn't there any more."], NotCopied(plan));
    }

    [Fact]
    public async Task SettingsFilesThatTakeTheWaysTogetherAreJudgedTogether()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(FreeHdBootCnf);
        _rig.Put(HosdMenu);
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + HosdMenu),
            FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem)),
            FileOf(HosdMenu, OsdMenu("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        var (free, osd) = (MenuText("OPL|" + OplItem), OsdMenu("OPL|" + OplItem));

        // Either alone leaves a way; both leave none.
        Assert.False(BayWays.Refuses(_setup, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(free) }));
        Assert.False(BayWays.Refuses(_setup, new Dictionary<string, byte[]?> { [HosdMenu] = Latin1(osd) }));
        AddText("FREEHDB.CNF", free, AddFolder("FMCB"));
        AddText("OSDMENU.CNF", osd, AddFolder("osdmenu"));

        var plan = await PlanAsync(Sysconf);

        Assert.Equal(["FMCB/FREEHDB.CNF"], Paths(plan.Files));
        Assert.Equal(["osdmenu\\OSDMENU.CNF · " + LastWay], NotCopied(plan));
    }

    [Fact]
    public async Task ANewSettingsFileWithAWayIsSentBeforeTheOneThatTakesIt()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(HosdMenu);
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + HosdMenu),
            new SetupFile(FreeHdBootCnf, null, false, false, null),
            FileOf(HosdMenu, OsdMenu("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        var osdmenu = AddFolder("osdmenu");
        AddText("OSDMENU.CNF", OsdMenu("OPL|" + OplItem), osdmenu);

        // By itself it takes the last way.
        Assert.Equal(["osdmenu\\OSDMENU.CNF · " + LastWay], NotCopied(await PlanAsync(Sysconf)));

        AddText("FREEHDB.CNF", MenuText("Loadout Bay|" + BayItem), AddFolder("FMCB"));
        var plan = await PlanAsync(Sysconf);

        Assert.Empty(NotCopied(plan));
        Assert.Equal(["FMCB/FREEHDB.CNF", "osdmenu/OSDMENU.CNF"], Paths(plan.Files));
        Assert.Equal(["FMCB/FREEHDB.CNF"], Paths(plan.Sent(OnPs2Already.Skip)));
    }

    [Fact]
    public async Task ARefusedSettingsFileRefusesNoOther()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(FreeHdBootCnf);
        _rig.Put(HosdMenu);
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + HosdMenu),
            FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem)),
            FileOf(HosdMenu, OsdMenu("OPL|" + OplItem))) with { Apps = [BayInApps()] });
        AddText("FREEHDB.CNF", MenuText("OPL|" + OplItem), AddFolder("FMCB"));
        AddText("OSDMENU.CNF", OsdMenu("Browser|" + OplItem), AddFolder("osdmenu"));

        var plan = await PlanAsync(Sysconf);

        Assert.Equal(["osdmenu/OSDMENU.CNF"], Paths(plan.Files));
        Assert.Equal(["FMCB\\FREEHDB.CNF · " + LastWay], NotCopied(plan));
    }

    [Fact]
    public async Task ASettingsFileTooBigToJudgeIsntSent()
    {
        _rig.Put(FreeHdBootCnf);
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        var menu = MenuText("Loadout Bay|" + BayItem);
        AddText("FREEHDB.CNF", menu + new string('#', (32 * 1024) + 1 - menu.Length));

        Assert.Equal(["FREEHDB.CNF · Loadout Bay reads settings files of up to 32 KB, and this one is bigger."], NotCopied(await PlanAsync(Sysconf, "FMCB")));

        // The biggest one it reads.
        _items.Clear();
        AddText("FREEHDB.CNF", menu + new string('#', (32 * 1024) - menu.Length));
        Assert.Equal(["FMCB/FREEHDB.CNF"], Paths((await PlanAsync(Sysconf, "FMCB")).Files));
    }

    [Fact]
    public async Task ASettingsFileIsAsLongAsTheBytesJudged()
    {
        _rig.Put(FreeHdBootCnf);
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        AddText("FREEHDB.CNF", MenuText("Loadout Bay|" + BayItem));
        // Changed since it was walked.
        _items[0] = _items[0] with { Size = 3 };

        Assert.Equal(MenuText("Loadout Bay|" + BayItem).Length, (await PlanAsync(Sysconf, "FMCB")).Files.Single().Size);
    }

    [Fact]
    public async Task ASettingsFileInAFolderEndingInADotIsJudgedByItsOwnBytes()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(FreeHdBootCnf);
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        var (dotted, plain) = (Path.Combine(_root, "FMCB."), Path.Combine(_root, "FMCB"));
        Directory.CreateDirectory(plain);
        Directory.CreateDirectory(@"\\?\" + dotted);
        try
        {
            File.WriteAllText(Path.Combine(plain, "FREEHDB.CNF"), MenuText("Loadout Bay|" + BayItem));
            File.WriteAllText(@"\\?\" + dotted + "\\FREEHDB.CNF", MenuText("OPL|" + OplItem));
            _items.Add(new PcItem(-1, dotted + "\\FREEHDB.CNF", "FREEHDB.CNF", false, 10, New));

            Assert.Equal(["FREEHDB.CNF · " + LastWay], NotCopied(await PlanAsync(Sysconf, "FMCB")));
        }
        finally
        {
            Directory.Delete(@"\\?\" + dotted, recursive: true);
        }
    }

    // The new file that would keep a way is left out by the last rule of all, so the one that takes the old way is too.
    [Fact]
    public async Task ASettingsFileIsJudgedByWhatStillGoesAfterEveryOtherRule()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _rig.Put(HosdMenu);
        _rig.Folder(FreeHdBootCnf + ".part");
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + HosdMenu),
            new SetupFile(FreeHdBootCnf, null, false, false, null),
            FileOf(HosdMenu, OsdMenu("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        AddText("OSDMENU.CNF", OsdMenu("OPL|" + OplItem), AddFolder("osdmenu"));
        AddText("FREEHDB.CNF", MenuText("Loadout Bay|" + BayItem), AddFolder("FMCB"));

        var plan = await PlanAsync(Sysconf);

        Assert.Equal(
            ["osdmenu\\OSDMENU.CNF · " + LastWay, "FMCB\\FREEHDB.CNF · A folder named FREEHDB.CNF.part is in the way."], NotCopied(plan));
        Assert.Empty(plan.Files);
    }

    // An OSDMenu file with these items, each "name|path".
    private static string OsdMenu(params string[] items) => string.Concat(items.Select((item, at) =>
        "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    // ---- Many files, a cancel, a failure ----

    [Fact]
    public async Task TenThousandFilesAreJudgedInAsManyRequestsAsTheyNeed()
    {
        var folder = AddFolder("SMALL");
        for (var i = 0; i < 10_000; i++)
        {
            Add("file-" + i.ToString("D5", CultureInfo.InvariantCulture) + ".txt", 1000, folder);
        }

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Question);
        Assert.Equal(10_000, plan.Files.Count);
        Assert.Equal(10_001, _rig.Bay.ClassesRequests.Sum(request => request.Count));
        Assert.InRange(_rig.Bay.ClassesRequests.Count, 3, 6);
        Assert.Equal("SMALL/file-09999.txt", plan.Files[^1].Inner);
    }

    [Fact]
    public async Task ACancelRefusesThePlan()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        Add("a.cfg", 10, AddFolder("CFG"));
        var into = await _rig.ReadAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforeNextCommand(cancel.Cancel);

        var plan = await PlanAsync(into, ct: cancel.Token);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Copy stopped", "Nothing was copied."), plan.Refusal!.News);
        Assert.Null(plan.Question);
        Assert.Empty(plan.Files);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherStickIsntPlannedFor(bool merges)
    {
        _rig.Put("mass0:/CFG/a.cfg");
        Add("b.cfg", 10, merges ? AddFolder("CFG") : -1);
        var into = await _rig.ReadAsync(Place.Stick);
        _rig.PutIn(CopyRig.AnotherStick);

        var plan = await PlanAsync(into);

        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it", "Nothing was copied. Check the files and try again."),
            plan.Refusal!.News);
        Assert.True(plan.Refusal.ReadAgain);
    }

    [Fact]
    public async Task AnotherStickInForOneListingAloneIsNoticed()
    {
        _rig.Put("mass0:/CFG/a.cfg");
        Add("b.cfg", 10, AddFolder("CFG"));
        var into = await _rig.ReadAsync(Place.Stick);
        _rig.Bay.BeforeCommand = command => _rig.PutIn(command == BayWire.CommandPathBrowse ? CopyRig.AnotherStick : CopyRig.Stick);

        Assert.Equal("The USB stick in the PS2 changed since Loadout read it", (await PlanAsync(into)).Refusal?.News.Headline);
    }

    [Fact]
    public async Task AFolderThatCantBeListedRefusesThePlan()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/b.cfg");
        Add("b.cfg", 10, AddFolder("CFG"));
        var into = await _rig.ReadAsync(CopyRig.Opl);
        _rig.Bay.FailListingAfter(1);

        var plan = await PlanAsync(into);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't read what's in CFG"), (plan.Refusal!.News.Kind, plan.Refusal.News.Headline));
        Assert.EndsWith(" Nothing was copied.", plan.Refusal.News.Detail, StringComparison.Ordinal);
        Assert.Empty(plan.Files);
    }

    [Fact]
    public async Task ACardTakenOutRefusesThePlan()
    {
        var card = Card().WithFolder("MINE");
        Add("a.txt", 10, AddFolder("MINE"));
        var into = await _rig.ReadAsync(Place.Card(0));
        card.TakenOut = true;

        var plan = await PlanAsync(into);

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 1 isn't in the PS2 any more", "Nothing was copied. Put it back, then Connect again."), plan.Refusal!.News);
    }

    [Fact]
    public async Task ALongGroupOfTheQuestionIsCounted()
    {
        for (var i = 0; i < 150; i++)
        {
            Add("[" + i.ToString(CultureInfo.InvariantCulture) + "].txt");
        }

        _leftOut.AddRange(Enumerable.Range(0, 120).Select(i => new PcLeftOut(-1, "Backup", LinkReason)));

        var items = (await PlanAsync(CopyRig.Opl)).Question!.Items;

        Assert.Equal(202, items.Count);
        Assert.Equal("and 50 more", items[100]);
        Assert.Equal("Not copied: Backup · " + LinkReason, items[101]);
        Assert.Equal("and 20 more", items[^1]);
    }

    // ---- A Restore ----

    [Fact]
    public async Task ARestoreGivesItsOwnNames()
    {
        // This PC keeps AUX as _AUX, and the second of two names that differ only in case as (2).
        _items.Add(new PcItem(-1, Path.Combine(_root, "_AUX"), "AUX", true, 0, null));
        _items.Add(new PcItem(0, Path.Combine(_root, "_AUX", "save (2).bin"), "SAVE.bin", false, 5, null));

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Question);
        Assert.Equal(["AUX"], Paths(plan.Folders));
        Assert.Equal(["AUX/SAVE.bin"], Paths(plan.Files));
        Assert.Equal(Path.Combine(_root, "_AUX", "save (2).bin"), plan.Files.Single().Source.Path);
    }

    private sealed class Hears(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value) => told.Add(value);
    }

    // ---- Another program's .part ----

    // None can be copied to this PC, so the file beside it isn't sent.
    [Fact]
    public async Task APartOf4GigabytesStaysAndItsFileIsntCopied()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv.part", 5L << 30);
        Add("film.mkv");
        Add("other");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(["other"], Paths(plan.Files));
        Assert.Equal(["film.mkv \u00B7 The PS2 would delete film.mkv.part, which is 4 GB or more, so this PC can't keep a copy of it."], NotCopied(plan));
    }

    [Fact]
    public async Task ThisPcNeedsRoomForAnothersPartToo()
    {
        _rig.Put("hdd0:+OPL/a.bin.part", 10_000);
        Add("a.bin");
        _pcFree = 12_288;
        Assert.Null((await PlanAsync(CopyRig.Opl)).Refusal);
        _pcFree = 12_287;

        var refused = (await PlanAsync(CopyRig.Opl)).Refusal!.News;

        Assert.StartsWith("There isn't room on this PC's drive ", refused.Headline, StringComparison.Ordinal);
        Assert.Contains("That needs 12 KB", refused.Detail, StringComparison.Ordinal);
    }

    // 200 seconds to read it from the stick; the file itself takes none to speak of.
    [Fact]
    public async Task TheTimeHasTheCopyOfAnothersPart()
    {
        _rig.PutSize("mass0:/a.bin.part", 97_000_000);
        Add("a.bin");

        Assert.Contains(" about 3 minutes", (await PlanAsync(Place.Stick)).Question!.Body, StringComparison.Ordinal);
    }

    // ---- What is or may be a save, by more than its name ----

    // A save as a folder of its own, by the icon.sys the PS2 has in it: into it, and with a folder added.
    [Theory]
    [InlineData("", true, 2)]
    [InlineData("", false, 3)]
    [InlineData("BESLES-50330RESI", true, 2)]
    [InlineData("BESLES-50330RESI", false, 3)]
    public async Task AFileBesideAnIconSysIsASaves(string into, bool icon, int options)
    {
        // The film is too long for a save, and makes the copy of the old files a long one.
        _rig.PutSize("mass0:/BESLES-50330RESI/data", 64L << 20);
        _rig.PutSize("mass0:/BESLES-50330RESI/film.mkv", 2L << 30);
        if (icon)
        {
            _rig.Put("mass0:/BESLES-50330RESI/icon.sys");
        }

        var folder = into.Length == 0 ? AddFolder("BESLES-50330RESI") : -1;
        Add("data", 10, folder);
        Add("film.mkv", 10, folder);

        Assert.Equal(options, (await PlanAsync(Place.Stick, into)).Answers.Count);
    }

    // The film alone may be replaced without a copy, icon.sys or not.
    [Fact]
    public async Task AFilmBesideAnIconSysIsNoSave()
    {
        _rig.Put("mass0:/SMS/icon.sys");
        _rig.PutSize("mass0:/SMS/film.mkv", 2L << 30);
        Add("film.mkv");
        Assert.Equal(3, (await PlanAsync(Place.Stick, "SMS")).Answers.Count);
    }

    // OPL's own cards in a folder of another name, by their length.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    public async Task ACardInAnyFolderIsAlwaysCopiedFirst(int longer, int options)
    {
        _rig.PutSize("mass0:/VMC old/SLES_544.39_0.bin", (8L << 20) + longer);
        _rig.PutSize("mass0:/VMC old/film.mkv", 2L << 30);
        var folder = AddFolder("VMC old");
        Add("SLES_544.39_0.bin", 10, folder);
        Add("film.mkv", 10, folder);

        Assert.Equal(options, (await PlanAsync(Place.Stick)).Answers.Count);
    }

    // The older .bak is a card by its own length, though the file it is of is none: it is kept too.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task AnOlderBakAsLongAsACardIsKeptFirst(int longer, bool kept)
    {
        _rig.Put("hdd0:+OPL/g.bin", 5000);
        _rig.PutSize("hdd0:+OPL/g.bin.bak", (8L << 20) + longer);
        Add("g.bin");

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal(kept, Assert.Single(plan.Files).OlderSave is not null);
        Assert.Contains("Deletes g.bin.bak \u00B7 The PS2 keeps the old g.bin under this name." + (kept ? " This PC keeps a copy first." : string.Empty), plan.Question!.Items);
    }

    [Fact]
    public async Task BesideASaveOutsideAVmcFolderSuchAFileIsntReplacedEither()
    {
        _rig.PutSize("hdd0:+OPL/film.mkv", 5L << 30);
        _rig.PutSize("hdd0:+OPL/Mcd001.ps2", 8 << 20);
        Add("film.mkv");
        Add("Mcd001.ps2", 8 << 20);

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Equal([OnPs2Already.ReplaceWithCopy, OnPs2Already.Skip], plan.Answers);
        Assert.Equal(["film.mkv \u00B7 The one there is 4 GB or more, so this PC can't keep a copy of it."], NotCopied(plan));
    }

    // The older .bak of a save goes with the replace: this PC keeps a copy of that too, and says so. Any other's goes as before.
    [Theory]
    [InlineData("Mcd001.ps2", true)]
    [InlineData("notes.txt", false)]
    public async Task TheOlderBakOfASaveIsKeptFirst(string name, bool kept)
    {
        _rig.Put("hdd0:+OPL/" + name, 5000);
        _rig.Put("hdd0:+OPL/" + name + ".bak", 10_000);
        Add(name);
        _pcFree = kept ? 20_480 : 8192;

        var plan = await PlanAsync(CopyRig.Opl);

        Assert.Null(plan.Refusal);
        Assert.Contains("Deletes " + name + ".bak \u00B7 The PS2 keeps the old " + name + " under this name." + (kept ? " This PC keeps a copy first." : string.Empty), plan.Question!.Items);
        Assert.StartsWith(kept ? "This PC's copies go to " : "This PC's copy goes to ", plan.Question.Note, StringComparison.Ordinal);

        // Its room on this PC is counted.
        _pcFree--;
        Assert.Contains("That needs " + (kept ? "20 KB" : "8 KB"), (await PlanAsync(CopyRig.Opl)).Refusal!.News.Detail, StringComparison.Ordinal);
    }

    // One of 4 GB or more can't be copied, so the save isn't replaced; nor where such a .bak may be there unseen.
    [Fact]
    public async Task ASaveWhoseOlderBakCantBeKeptIsntReplaced()
    {
        _rig.Put("hdd0:+OPL/Mcd001.ps2", 5000);
        _rig.PutSize("hdd0:+OPL/Mcd001.ps2.bak", 5L << 30);
        Add("Mcd001.ps2");
        Add("other");

        Assert.Equal(["Mcd001.ps2 \u00B7 The PS2 would delete Mcd001.ps2.bak, which is 4 GB or more, so this PC can't keep a copy of it."], NotCopied(await PlanAsync(CopyRig.Opl)));
    }

    [Fact]
    public async Task ASaveWhoseOlderBakMayBeThereUnseenIsntReplaced()
    {
        // Its .part would be unseen too: that one is Loadout's own.
        var folder = string.Join('/', Enumerable.Repeat(new string('f', 59), 3)) + "/" + new string('g', 10);
        var name = new string('n', 253 - "hdd0:+OPL/".Length - folder.Length - 1 - ".ps2".Length) + ".ps2";
        _rig.Put("hdd0:+OPL/" + folder + "/" + name, 5000);
        _rig.Put("hdd0:+OPL/" + folder + "/" + name + ".bak");
        _unfinished = new UnfinishedParts(CopyRig.Opl, [folder + "/" + name], []);
        Add(name);

        var plan = await PlanAsync(CopyRig.Opl, folder);

        Assert.Empty(plan.Files);
        Assert.Equal([name + " \u00B7 " + FilesTexts.WouldDeleteUnseen(name + ".bak")], NotCopied(plan));
    }
}
