using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Whether OPL's partition can be changed, the new one's name, and the question (<see cref="OplMovePlans"/>).</summary>
public sealed class OplMovePlanTests
{
    private const long Mb = 1L << 20;
    private const string Known = "opl_move=none\n";
    private const string FmcbCnf = "mc0:/SYS-CONF/FREEMCB.CNF";
    private const string Note = " less is free for games until you remove the old partition. If this PC goes off, the PS2 goes on by itself. If the PS2 goes off, connect again: Loadout says what is left to do.";

    private static readonly OplMenuLook NoMenus = (_, _, _, _, _) => Task.FromResult(OplMenuPlan.None);

    // OPL's partition as counted: the files' bytes are made at their size, so that none are held.
    private static void Holds(FakeLoadoutBay bay, int files, long bytes, long totalMb, long usedMb, string partition = "+OPL")
    {
        var root = "hdd0:" + partition;
        bay.PathFolders.UnionWith([root, root + "/ART"]);
        for (var i = 0; i < files; i++)
        {
            bay.PathSizes[root + "/ART/" + i + ".png"] = i == 0 ? bytes - (bytes / files * (files - 1)) : bytes / files;
        }

        bay.PlaceSpaces[root] = new BayPlaceSpace(totalMb * Mb, (totalMb - usedMb) * Mb, 8192, true, 0);
    }

    // 298 GB, a list that ends at 176 GB with no gap over 1 GB, and 128 MB for OPL, 118 of them in use.
    private static FakeLoadoutBay OwnersDisk(string version = "0.12.0")
    {
        var bay = new FakeLoadoutBay(version: version, disk: new BayFreeSpace(625142448, 0));
        bay.Partitions =
        [
            new("__mbr", 128, FakePartitionKind.Mbr), new("__net", 128), new("__system", 256), new("__sysconf", 512), new("__common", 1024),
            new("+OPL", 128), FakePartition.Gap(128), FakePartition.Gap(256), FakePartition.Gap(512), FakePartition.Gap(1024),
            new("PP.SLUS-20312..GAME", (176 * 1024) - 4096, FakePartitionKind.Game),
        ];
        Holds(bay, 253, 100 * Mb, 128, 118);
        return bay;
    }

    // Sony's 40 GB disk with games up to where a partition of so many MB is the largest that fits at its end.
    private static FakeLoadoutBay FortyGigabytes(int last = 1024)
    {
        var bay = new FakeLoadoutBay(version: "0.12.0", disk: new BayFreeSpace(80418240, 0));
        bay.Partitions =
        [
            new("__mbr", 128, FakePartitionKind.Mbr), new("__common", 512), new("+OPL", 128), new("+FILES", 256),
            new("PP.SLUS-20312..GAME", (37 * 1024) - last, FakePartitionKind.Game),
        ];
        Holds(bay, 1240, 124 * Mb, 128, 124);
        return bay;
    }

    private static async Task<OplMovePlan> PlanAsync(
        FakeLoadoutBay bay, long wanted = 0, bool fromMessage = false, OplMenuLook? menus = null, SetupSnapshot? setup = null,
        IProgress<CardNews>? progress = null, string? updates = null, OplSizeAsked? asked = null, CancellationToken token = default)
    {
        SetupSnapshot read;
        using (var first = await LoadoutBayClient.ConnectAsync(Host, bay.Port, CancellationToken.None))
        {
            read = setup ?? Snapshot(string.Empty) with { Info = await first.GetConsoleInfoAsync(CancellationToken.None) };
        }

        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port, CancellationToken.None);
        var plan = await OplMovePlans.PlanAsync(client, new FilesContext(read, null, null), wanted, fromMessage, menus ?? NoMenus, progress, token, updates, asked);
        Assert.True(plan.Question is null != plan.Refusal is null);
        Assert.False(bay.OplJobRuns);
        Assert.Empty(bay.OplRequests);
        return plan;
    }

    private static CardView Shown(OplMovePlan plan, int option) => plan.Question!.Show!(new FileAnswer(option, 0, string.Empty));

    private static async Task<CardNews> RefusedAsync(FakeLoadoutBay bay, long wanted = 0, bool fromMessage = false, SetupSnapshot? setup = null) =>
        (await PlanAsync(bay, wanted, fromMessage, setup: setup)).Refusal!.News;

    // ---- The question ----

    [Fact]
    public async Task TheOwnersDiskOffersAllFiveSizesAndStartsOnOneGigabyte()
    {
        using var bay = OwnersDisk();
        var plan = await PlanAsync(bay);

        Assert.Equal(("+OPL", "+OPL2"), (plan.From, plan.To));
        Assert.Equal([512, 1024, 2048, 4096, 8192], plan.Sizes);
        var question = plan.Question!;
        Assert.Equal(
            ("Change OPL's partition size?", "_Change size", "Cancel", CardQuestionKind.Question, true),
            (question.Title, question.Confirm, question.Cancel, question.Kind, question.CancelIsDefault));
        Assert.Equal(["512 MB", "1 GB (recommended)", "2 GB", "4 GB", "8 GB"], question.Picker!.Options);
        Assert.Equal(("New size", 1), (question.Picker.Label, question.Picker.Selected));
        Assert.Equal(
            "Your games and saves stay. Loadout copies OPL's apps, artwork, settings and memory cards into a new, bigger partition, checks the copy, then switches OPL to it. "
                + "This takes about 2 minutes. Leave the PS2 on until it's done.",
            question.Body);
        Assert.Equal(
            [
                "New: +OPL2, 1 GB, with about 890 MB free (now 10 MB). Room for about 110 more memory cards of 8 MB.",
                "Copied: 253 files, 100 MB",
                "Kept: +OPL, the old partition, as a backup",
            ],
            question.Items);
        Assert.Equal("1 GB" + Note, question.Note);
        Assert.False(question.NoteWarns || question.Destructive);

        var two = Shown(plan, 2);
        Assert.Equal("New: +OPL2, 2 GB, with about 1.8 GB free (now 10 MB). Room for about 230 more memory cards of 8 MB.", two.Items[0]);
        Assert.Equal("2 GB" + Note, two.Note);
        Assert.Equal((CardQuestionKind.Question, true, true, "_Change size"), (two.Kind, two.CancelIsDefault, two.CanConfirm, two.Confirm));
        Assert.Equal(2048, plan.SizeOf(new FileAnswer(2, 0, string.Empty)));
    }

    [Fact]
    public async Task ASmallerDiskOffersWhatItTakesAndSaysWhyNotMore()
    {
        using var bay = FortyGigabytes();
        var plan = await PlanAsync(bay);

        Assert.Equal([512, 1024], plan.Sizes);
        Assert.Equal("Loadout makes partitions of up to 1 GB on this hard disk. 1 GB" + Note, plan.Question!.Note);
        Assert.Contains("Copied: 1,240 files, 124 MB", plan.Question.Items);
        Assert.Contains("This takes about 3 minutes.", plan.Question.Body, StringComparison.Ordinal);
    }

    // A big disk could have more, but games stand where it would be.
    [Fact]
    public async Task ABigDiskWithoutAFreePieceForMoreSaysThat()
    {
        using var bay = OwnersDisk();
        bay.Partitions!.Add(new("PP.SLUS-20001..ODD", 121 * 1024, FakePartitionKind.Game));
        var plan = await PlanAsync(bay);

        Assert.Equal([512, 1024], plan.Sizes);
        Assert.Equal("Bigger sizes don't fit on this hard disk now. 1 GB" + Note, plan.Question!.Note);
        Assert.StartsWith("Bigger sizes don't fit on this hard disk now. 512 MB less", Shown(plan, 0).Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithOneSizeThereIsNoPickerAndTheNoteSaysWhyOneGigabyteIsntThere()
    {
        using var bay = FortyGigabytes(last: 512);
        var plan = await PlanAsync(bay, wanted: 8 * Mb, fromMessage: true);

        Assert.Equal([512], plan.Sizes);
        var question = plan.Question!;
        Assert.Equal(("Make OPL's partition bigger?", "_Make it bigger"), (question.Title, question.Confirm));
        Assert.Null(question.Picker);
        Assert.Null(question.Show);
        Assert.StartsWith("New: +OPL2, 512 MB, with about 370 MB free (now ", question.Items[0], StringComparison.Ordinal);
        Assert.EndsWith("). Room for about 47 more memory cards of 8 MB.", question.Items[0], StringComparison.Ordinal);
        Assert.Equal("It has room for the 8 MB that didn't fit. Bigger sizes don't fit on this hard disk now. 512 MB" + Note, question.Note);
        Assert.Equal(512, plan.SizeOf(FileAnswer.Yes));
    }

    // Of a partition of 1 GB on a disk that can have no bigger one, and of one whose disk only has no piece for it now: the question says so first, and
    // never that it makes anything bigger.
    [Theory]
    [InlineData(false, "It can't be bigger on this hard disk. Your games and saves stay.")]
    [InlineData(true, "It can't be bigger now: the hard disk has no free piece for that. Your games and saves stay.")]
    public async Task WhereEverySizeIsSmallerTheQuestionSaysSo(bool big, string begins)
    {
        using var bay = big ? OwnersDisk() : FortyGigabytes(last: 1024 + 512);
        bay.Partitions!.RemoveAll(partition => partition is { Kind: FakePartitionKind.Gap, Megabytes: > 512 } or { Name: "+OPL" });
        bay.Partitions.Add(new("+OPL", 1024));
        if (big)
        {
            bay.Partitions.Add(new("PP.SLUS-20001..ODD", 121 * 1024, FakePartitionKind.Game));
        }

        Holds(bay, 100, 100 * Mb, 1024, 118);
        var plan = await PlanAsync(bay);

        Assert.All(plan.Sizes, megabytes => Assert.True(megabytes < 1024));
        var question = plan.Question!;
        Assert.Equal(("Make OPL's partition smaller?", "_Make it smaller"), (question.Title, question.Confirm));
        Assert.StartsWith(begins, question.Body, StringComparison.Ordinal);
        Assert.Contains("into a new, smaller partition", question.Body, StringComparison.Ordinal);
        Assert.Equal("512 MB" + Note, question.Note);
    }

    // 200 games without a memory card take 1.6 GB: 2 GB is recommended then, and the question starts on it.
    [Theory]
    [InlineData(40, 0, 1024)]
    [InlineData(200, 0, 2048)]
    [InlineData(200, 150, 1024)]
    [InlineData(1100, 0, 1024)]
    public async Task TheSizeRecommendedHasRoomForACardForEachGame(int games, int cards, int recommended)
    {
        using var bay = OwnersDisk();
        bay.Partitions!.RemoveAll(partition => partition.Kind == FakePartitionKind.Game);
        for (var i = 0; i < games; i++)
        {
            bay.Partitions.Add(new($"PP.SLUS-{21000 + i}..G", 128, FakePartitionKind.Game));
        }

        bay.PathFolders.Add("hdd0:+OPL/VMC");
        for (var i = 0; i < cards; i++)
        {
            bay.PathSizes[$"hdd0:+OPL/VMC/SLUS_{210 + (i / 100)}.{i % 100:00}_0.bin"] = 1;
        }

        var plan = await PlanAsync(bay);

        var picker = plan.Question!.Picker!;
        Assert.Equal(recommended, plan.Sizes[picker.Selected]);
        Assert.Equal([FilesTexts.OplSize(recommended, recommended: true)], picker.Options.Where(option => option.Contains("recommended", StringComparison.Ordinal)));
    }

    // "Try again…" after another Loadout, or OPL itself, changed something meanwhile: the size asked for, and never a smaller one where that was bigger than
    // what OPL had; and nothing is asked where OPL's partition has it by now.
    [Fact]
    public async Task ATryAgainIsAboutTheSizeAskedFor()
    {
        using var bay = OwnersDisk();
        Assert.Equal(4096, SizeShown(await PlanAsync(bay, asked: new OplSizeAsked(4096, true))));

        // By now OPL has 1 GB of the disk, and only 512 MB would fit besides.
        bay.Partitions!.RemoveAll(partition => partition is { Kind: FakePartitionKind.Gap, Megabytes: > 512 } or { Name: "+OPL" });
        bay.Partitions.Add(new("+OPL", 1024));
        bay.Partitions.Add(new("PP.SLUS-20001..ODD", 121 * 1024, FakePartitionKind.Game));
        Holds(bay, 100, 100 * Mb, 1024, 118);

        var news = (await PlanAsync(bay, asked: new OplSizeAsked(1024, true))).Refusal!;
        Assert.Equal(
            (CardNewsKind.Info, "OPL's partition is 1 GB now", "It was changed meanwhile, so there is nothing left to do.", OplNext.None),
            (news.News.Kind, news.News.Headline, news.News.Detail, news.Next));
        Assert.Equal("OPL's partition is 1 GB now", (await PlanAsync(bay, asked: new OplSizeAsked(512, true))).Refusal!.News.Headline);

        // 2 GB isn't there: that is said, and 512 MB isn't put in its place. Who asked for a smaller one is asked for that.
        Assert.Equal("There isn't room for a new OPL partition", (await PlanAsync(bay, asked: new OplSizeAsked(2048, true))).Refusal!.News.Headline);
        Assert.Equal([512], (await PlanAsync(bay, asked: new OplSizeAsked(512, false))).Sizes);
    }

    private static int SizeShown(OplMovePlan plan) => plan.Sizes[plan.Question!.Picker!.Selected];

    [Fact]
    public async Task TheRoomForLoadoutBaysUpdateIsNotCountedForMemoryCards()
    {
        using var bay = FortyGigabytes(last: 512);
        var app = new PsApp("Loadout-Bay", "Loadout Bay", "loadout-bay.elf", 4 * Mb, new string('a', 64), null, "0.12.0", false, true, [])
        {
            Path = "hdd0:+OPL/APPS/Loadout-Bay",
            Files = [new PsAppFile("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", 4 * Mb)],
        };
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var setup = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync(), Apps = [app] };
        client.Dispose();

        Assert.EndsWith("). Room for about 46 more memory cards of 8 MB.", (await PlanAsync(bay, setup: setup)).Question!.Items[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task APartitionOverOneGigabyteIsNotToldThatBiggerSizesDontFit()
    {
        using var bay = OwnersDisk();
        bay.Partitions![5] = new FakePartition("+OPL", 2048);
        Holds(bay, 100, 100 * Mb, 2048, 118);
        bay.Partitions.RemoveAll(partition => partition is { Kind: FakePartitionKind.Gap, Megabytes: not 512 });
        bay.Partitions.Add(new FakePartition("PP.SLUS-20001..ODD", 5, FakePartitionKind.Game));

        var plan = await PlanAsync(bay);

        Assert.Equal([512], plan.Sizes);
        Assert.Equal("512 MB" + Note, plan.Question!.Note);
    }

    [Fact]
    public async Task FromAMessageOnlyBiggerSizesFromTheTabSmallerOnesToo()
    {
        using var bay = OwnersDisk();
        bay.Partitions![5] = new FakePartition("+OPL", 4096);
        Holds(bay, 100, 100 * Mb, 4096, 700);

        Assert.Equal([8192], (await PlanAsync(bay, fromMessage: true)).Sizes);
        var plan = await PlanAsync(bay);

        Assert.Equal([1024, 2048, 8192], plan.Sizes);
        Assert.Contains("into a new, smaller partition", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Contains("into a new, bigger partition", Shown(plan, 2).Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Bigger sizes", plan.Question.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(8, new[] { 512, 1024, 2048, 4096, 8192 }, 1)]
    [InlineData(380, new[] { 1024, 2048, 4096, 8192 }, 0)]
    public async Task WhatDidntFitHasRoomInEverySizeAndAMessageStartsOnOneGigabyteToo(long wantedMb, int[] sizes, int selected)
    {
        using var bay = OwnersDisk();
        var plan = await PlanAsync(bay, wantedMb * Mb, fromMessage: true);

        Assert.Equal(sizes, plan.Sizes);
        Assert.Equal(selected, plan.Question!.Picker!.Selected);
        Assert.Equal("1 GB (recommended)", Assert.Single(plan.Question.Picker.Options, option => option.Contains("recommended", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ALongCopyTellsThatNobodyCanPlayMeanwhile()
    {
        using var bay = OwnersDisk();
        bay.Partitions![5] = new FakePartition("+OPL", 4096);
        Holds(bay, 10, 3000 * Mb, 4096, 3000);

        Assert.Contains(
            " This takes about 40 minutes. Leave the PS2 on until it's done. You can't play until it's done.", (await PlanAsync(bay)).Question!.Body, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromMinutes(10), TransferTime.OfOplMove(560L * 1_380_000, 200));

        // Small files cost a time of their own: 10,000 of 5 KB aren't "less than a minute".
        Assert.Equal("about 9 minutes", TransferTime.Words(TransferTime.OfOplMove(50_000_000, 10_000)));
    }

    // ---- The start-up menus in it ----

    private static StartupMenu Menu(SetupSnapshot setup) => Assert.Single(StartupMenus.Of(setup).Menus);

    private static OplMenuChange Change(StartupMenu menu, params string[] items) => new(menu, menu.Paths.ToDictionary(path => path, _ => (byte[]?)[]), items);

    private static OplMenuLook Finds(params OplMenuChange[] changes) => (_, _, _, _, _) => Task.FromResult(new OplMenuPlan(changes, []));

    [Theory]
    [InlineData("Loadout Bay", "Loadout Bay")]
    [InlineData("A|B|C|D", "A, B, C and D")]
    [InlineData("A|B|C|D|E|F|G", "A, B, C and 4 more")]
    [InlineData("Open PS2 Loader|Loadout Bay|HDLGameInstaller", "Open PS2 Loader, Loadout Bay and HDLGameInstaller")]
    public async Task TheBoxNamesTheItemsThatStartFromTheNewPartition(string items, string named)
    {
        using var bay = OwnersDisk();
        var menu = Menu(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));

        var plan = await PlanAsync(bay, menus: Finds(Change(menu, items.Split('|'))));

        Assert.Equal("Changed: Free HDBoot's menu starts " + named + " from +OPL2", plan.Question!.Items[2]);
        Assert.Contains(" Leave the PS2 on until it's done.", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(4, plan.Question.Items.Count);
        Assert.Single(plan.Menus.Changes);
    }

    [Fact]
    public async Task AMenuOnACardOrTheStickMustStayInAndPs2bblsButtonsAreNamedByTheirButtons()
    {
        using var bay = OwnersDisk();
        var card = Menu(Snapshot(LaunchersInfo("0", "fmcb|" + FmcbCnf), FileOf(FmcbCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));
        var buttons = Menu(Snapshot(LaunchersInfo("0", "ps2bbl|mass0:/PS2BBL/CONFIG.INI"), FileOf("mass0:/PS2BBL/CONFIG.INI", "LK_AUTO_E1 = hdd0:+OPL:pfs:/OPNPS2LD.ELF\r\n")));

        var plan = await PlanAsync(bay, menus: Finds(Change(card, "OPL")));
        Assert.Contains("Leave the PS2 on, and memory card 1 in it, until it's done.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Contains("Changed: FreeMcBoot's menu on memory card 1 starts OPL from +OPL2", plan.Question.Items);

        plan = await PlanAsync(bay, menus: Finds(Change(card, "OPL"), Change(buttons, "Open PS2 Loader (no button)", "Loadout Bay (L2)")));
        Assert.Contains("Leave the PS2 on, and memory card 1 and the USB stick in it, until it's done.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Contains("Changed: PS2BBL's buttons on the USB stick start Open PS2 Loader (no button) and Loadout Bay (L2) from +OPL2", plan.Question.Items);

        var both = Change(card, "OPL") with { Files = new Dictionary<string, byte[]?> { [FmcbCnf] = [], ["mc1:/SYS-CONF/FREEMCB.CNF"] = [] } };
        Assert.Contains("Leave the PS2 on, and both memory cards in it, until it's done.", (await PlanAsync(bay, menus: Finds(both))).Question!.Body, StringComparison.Ordinal);
    }

    // No launcher has started a program from a moved partition on a real PS2 yet: whoever has a menu that changes keeps another way to start it.
    [Fact]
    public async Task WhereAStartUpMenuChangesAnotherWayToStartThePs2IsAskedForFirst()
    {
        const string Warns = " The PS2's start-up menu then starts its programs from the new partition. That hasn't been tried on a real PS2 yet, so have another way to start the PS2 at hand, ";
        using var bay = OwnersDisk();
        var disk = Menu(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));
        var card = Menu(Snapshot(LaunchersInfo("0", "fmcb|" + FmcbCnf), FileOf(FmcbCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));

        Assert.EndsWith(Warns + "such as a memory card with FreeMcBoot.", (await PlanAsync(bay, menus: Finds(Change(disk, "OPL")))).Question!.Body, StringComparison.Ordinal);

        // A card whose own menu changes is no other way.
        Assert.EndsWith(Warns + "such as a second memory card with FreeMcBoot.", (await PlanAsync(bay, menus: Finds(Change(card, "OPL")))).Question!.Body, StringComparison.Ordinal);

        // With no menu to change nothing of it is said.
        Assert.DoesNotContain("another way to start", (await PlanAsync(bay)).Question!.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "another way to start", (await PlanAsync(bay, menus: Keeps(new OplMenuStays(card, "OPL", "why") { StartsFromOld = true }))).Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMenuThatStaysAsItIsHasALineOfItsOwnAndNeedsNoCard()
    {
        using var bay = OwnersDisk();
        var card = Menu(Snapshot(LaunchersInfo("0", "fmcb|" + FmcbCnf), FileOf(FmcbCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));

        var plan = await PlanAsync(bay, menus: Keeps(new OplMenuStays(card, "OPL", "why") { StartsFromOld = true }));

        Assert.Equal(["Not changed: FreeMcBoot's menu on memory card 1. It goes on starting OPL from +OPL, which works."], plan.Question!.Items.Skip(3));
        Assert.Contains(" Leave the PS2 on until it's done.", plan.Question.Body, StringComparison.Ordinal);
    }

    // The menus as the PS2 has them: what starts from the partition OPL leaves, or from one it left before, by the files there now.
    [Fact]
    public async Task TheMenusOwnLookGoesIntoTheQuestion()
    {
        const string App = ":pfs:/APPS/OPL/OPNPS2LD.ELF";
        const string Mbr = "hdd0:__sysconf/osdmenu/OSDMBR.CNF";
        using var bay = OwnersDisk();
        bay.WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", [1]);
        bay.ConsoleInfo += "opl_move=ended|move|+OPL9|+OPL|128||done|0|0|0|ab\nopl_left=+OPL9|\nlauncher=fmcb|" + FmcbCnf + "\nlauncher=osdmbr|" + Mbr + "\n";
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var read = Snapshot(
            string.Empty,
            FileOf(FmcbCnf, MenuText("OPL|hdd0:+OPL" + App, "Old OPL|hdd0:+OPL9" + App, "Gone|hdd0:+OPL:pfs:/APPS/GONE.ELF")),
            FileOf(Mbr, "boot_start = hdd0:+OPL" + App + "\r\n")) with { Info = await client.GetConsoleInfoAsync() };
        client.Dispose();

        var plan = await PlanAsync(bay, menus: OplMovePlans.LookAtMenus, setup: read);

        var change = Assert.Single(plan.Menus.Changes);
        Assert.Equal(["OPL", "Old OPL"], change.Items);
        Assert.Contains("hdd0:+OPL2" + App, System.Text.Encoding.Latin1.GetString(change.Files[FmcbCnf]!), StringComparison.Ordinal);
        Assert.Equal(
            [
                "Changed: FreeMcBoot's menu on memory card 1 starts OPL and Old OPL from +OPL2",
                "Kept: +OPL, the old partition, as a backup",
                "Not changed: a start-up menu. OSDMBR.CNF on the hard disk still starts programs from the old partition. That works.",
            ],
            plan.Question!.Items.Skip(2));
        Assert.False(bay.PathFiles.ContainsKey("hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF"));
    }

    private static OplMenuLook Keeps(params OplMenuStays[] stays) => (_, _, _, _, _) => Task.FromResult(new OplMenuPlan([], stays));

    // That a menu goes on starting something, and that it works, is said only where that is known.
    [Fact]
    public async Task AMenuLoadoutDoesntKnowEnoughOfSaysOnlyWhyItStays()
    {
        using var bay = OwnersDisk();
        var card = Menu(Snapshot(LaunchersInfo("0", "fmcb|" + FmcbCnf), FileOf(FmcbCnf, MenuText("OPL|hdd0:+OPL:pfs:/OPNPS2LD.ELF"))));
        var buttons = Menu(Snapshot(LaunchersInfo("0", "ps2bbl|mass0:/PS2BBL/CONFIG.INI"), FileOf("mass0:/PS2BBL/CONFIG.INI", "LK_AUTO_E1 = hdd0:+OPL:pfs:/OPNPS2LD.ELF\r\n")));

        var plan = await PlanAsync(bay, menus: Keeps(
            new OplMenuStays(card, string.Empty, "Loadout couldn't read FREEMCB.CNF."),
            new OplMenuStays(card, string.Empty, "Loadout couldn't read FREEMCB.CNF.") { StartsFromOld = true },
            new OplMenuStays(card, "OPL and wLaunchELF", "This memory card starts several PS2 models, so Loadout only shows its menu"),
            new OplMenuStays(buttons, "OPL (no button)", "Loadout can't read every line of CONFIG.INI, so it changes nothing in PS2BBL."),
            new OplMenuStays(card, "OPL", "FreeMcBoot's item OPL still uses a file in the old partition. That works."),
            new OplMenuStays(null, "programs", "OSDMBR.CNF on the hard disk still starts programs from the old partition. That works.")));

        Assert.Equal(
            [
                "Not changed: FreeMcBoot's menu on memory card 1. Loadout couldn't read FREEMCB.CNF.",
                "Not changed: FreeMcBoot's menu on memory card 1. Loadout couldn't read FREEMCB.CNF.",
                "Not changed: FreeMcBoot's menu on memory card 1. This memory card starts several PS2 models, so Loadout only shows its menu.",
                "Not changed: PS2BBL's buttons on the USB stick. Loadout can't read every line of CONFIG.INI, so it changes nothing in PS2BBL.",
                "Not changed: FreeMcBoot's menu on memory card 1. FreeMcBoot's item OPL still uses a file in the old partition. That works.",
                "Not changed: a start-up menu. OSDMBR.CNF on the hard disk still starts programs from the old partition. That works.",
            ],
            plan.Question!.Items.Skip(3));
        Assert.DoesNotContain(plan.Question.Items, item => item.Contains("which works", StringComparison.Ordinal));
    }

    // ---- What else the plan has ----

    [Theory]
    [InlineData("bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n", true)]
    [InlineData("bay=hdd0:+OPL9/APPS/Loadout-Bay/loadout-bay.elf\n", true)]
    [InlineData("bay=hdd0:+OPLX/APPS/Loadout-Bay/loadout-bay.elf\n", false)]
    [InlineData("bay=hdd0:+opl/APPS/Loadout-Bay/loadout-bay.elf\n", false)]
    [InlineData("bay=hdd0:+opl9/APPS/Loadout-Bay/loadout-bay.elf\n", false)]
    [InlineData("bay=mass0:/loadout-bay.elf\n", false)]
    [InlineData("", false)]
    public async Task LoadoutBayStartsAgainOnlyFromAPartitionOplLeaves(string line, bool restarts)
    {
        using var bay = OwnersDisk();
        bay.ConsoleInfo += line + "opl_move=ended|switch|+OPL9|+OPL|0||done|0|0|0|ab\nopl_left=+OPL9|2026-12-01\nopl_left=+OPL8|\n";
        bay.Partitions![6] = new FakePartition("+OPL9", 128);

        var plan = await PlanAsync(bay, updates: "0.12.0");

        Assert.Equal((restarts, "0.12.0"), (plan.RestartsBay, plan.UpdatesBayTo));
        Assert.Equal(["+OPL9"], plan.Lefts.Select(left => left.Name));
        Assert.DoesNotContain(plan.Question!.Items, item => item.Contains("+OPL9", StringComparison.Ordinal) || item.Contains("0.12.0", StringComparison.Ordinal));
    }

    [Fact]
    public void ALoadoutBayStartedForThisSaysNoVersion()
    {
        Assert.Equal(
            ("Starting the new Loadout Bay", "It runs until the PS2 is switched off; then it's saved in the bigger partition."),
            (FilesTexts.StartingNewBay.Headline, FilesTexts.StartingNewBay.Detail));
    }

    [Fact]
    public async Task TheReadIsToldInOneLineAndStops()
    {
        using var bay = OwnersDisk();
        var told = new List<CardNews>();
        await PlanAsync(bay, progress: new Heard(told));
        Assert.Equal(("Reading OPL's partition", "Counting OPL's files."), (told[0].Headline, told[0].Detail));

        using var stop = new CancellationTokenSource();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathTree)
            {
                stop.Cancel();
            }
        };
        var news = (await PlanAsync(bay, token: stop.Token)).Refusal!.News;
        Assert.Equal(("OPL's partition wasn't changed", "You stopped it before anything was changed."), (news.Headline, news.Detail));
    }

    private sealed class Heard(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value) => told.Add(value);
    }

    // ---- The new partition's name ----

    internal static BayPartitions ListOf(IReadOnlyList<string> names) => Disk([.. names]);

    private static BayPartitions Disk(params string[] names) =>
        new(1L << 38, 1L << 37, 0, false, 8192, [512], 0, [.. names.Select(name => new BayPartition(name, true, 128, 1, true, true, string.Empty))]);

    [Fact]
    public void TheNameIsTheNextNumberThatIsFreeInAnyCase()
    {
        Assert.Equal("+OPL2", OplMovePlans.NextName(Disk("+OPL"), Snapshot()));
        Assert.Equal("+OPL3", OplMovePlans.NextName(Disk("+OPL", "+opl2"), Snapshot()));
        Assert.Equal("+OPL2", OplMovePlans.NextName(Disk("+OPL3", "+OPL20", "+OPL2X"), Snapshot()));
        Assert.Equal("+OPL11", OplMovePlans.NextName(Disk([.. Enumerable.Range(2, 9).Select(number => "+OPL" + number)]), Snapshot()));
    }

    [Theory]
    [InlineData("hdd0:+OPL2:pfs:/OPNPS2LD.ELF", "+OPL3")]
    [InlineData("hdd0:+opl2/OPNPS2LD.ELF", "+OPL3")]
    [InlineData("hdd0:+OPL2:PATINFO", "+OPL3")]
    [InlineData("hdd0:+OPL20:pfs:/OPNPS2LD.ELF", "+OPL2")]
    [InlineData("mc0:/+OPL2/OPNPS2LD.ELF", "+OPL2")]
    public void ANameAMenuStillStartsSomethingFromIsPassedOver(string path, string name) =>
        Assert.Equal(name, OplMovePlans.NextName(Disk("+OPL"), Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("OPL|" + path)))));

    [Fact]
    public void SoIsOneALauncherLoadoutDoesntReadStarts() =>
        Assert.Equal("+OPL4", OplMovePlans.NextName(Disk("+OPL"), Snapshot(PlusOplInfo + "launch=hdd0:+OPL2/OPNPS2LD.ELF\nlaunch=hdd0:+OPL3\n")));

    // ---- No question ----

    [Fact]
    public async Task ADiskWithoutAPieceSaysHowBigTheLargestIs()
    {
        using var bay = FortyGigabytes(last: 256);
        var news = await RefusedAsync(bay);
        Assert.Equal((CardNewsKind.Warn, "There isn't room for a new OPL partition"), (news.Kind, news.Headline));
        Assert.Equal(
            "The hard disk has no free piece of 512 MB; the largest that fits is 256 MB. Removing games you don't play, on Installed Games, can make room.", news.Detail);

        // With the room that was missing it takes a bigger one.
        using var half = FortyGigabytes(last: 512);
        news = await RefusedAsync(half, wanted: 400 * Mb, fromMessage: true);
        Assert.StartsWith("The hard disk has no free piece of 1 GB; the largest that fits is 512 MB.", news.Detail, StringComparison.Ordinal);
    }

    // 2 GB in one piece is over what the PS2's driver makes on a 40 GB disk, however much is free: removing games wouldn't help.
    [Fact]
    public async Task ASizeTheDiskCantHaveIsNeitherOfferedNorToldAsMissingRoom()
    {
        using var bay = FortyGigabytes(last: 8192);
        Assert.Equal([512, 1024], (await PlanAsync(bay)).Sizes);

        var news = await RefusedAsync(bay, wanted: 1200 * Mb, fromMessage: true);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition can't be made big enough"), (news.Kind, news.Headline));
        Assert.Equal("OPL's files need 2 GB, and Loadout makes partitions of up to 1 GB on this hard disk. " + MakeRoom, news.Detail);
        Assert.DoesNotContain("Removing games", news.Detail, StringComparison.Ordinal);
    }

    // The way out of every such refusal.
    private const string MakeRoom = "To make room, delete memory cards no game uses, or apps.";

    // 33 GB free, and 8 MB wanted. A partition made in pieces with another program can be over the largest.
    [Theory]
    [InlineData(1024, "OPL has one that big.")]
    [InlineData(1536, "OPL has a bigger one already.")]
    public async Task WhereOplHasTheLargestTheDiskCanHaveThatIsSaid(int megabytes, string has)
    {
        using var bay = FortyGigabytes(last: 8192);
        bay.Partitions![2] = new FakePartition("+OPL", megabytes);
        Holds(bay, 100, 900 * Mb, megabytes, megabytes - 124);

        var news = await RefusedAsync(bay, wanted: 8 * Mb, fromMessage: true);
        Assert.Equal((CardNewsKind.Warn, "OPL's partition can't be bigger"), (news.Kind, news.Headline));
        Assert.Equal("Loadout makes partitions of up to 1 GB on this hard disk, and " + has + " " + MakeRoom, news.Detail);

        // From the Files tab a smaller one is what doesn't fit.
        news = await RefusedAsync(bay);
        Assert.Equal((CardNewsKind.Warn, "No other size fits OPL's files"), (news.Kind, news.Headline));
        Assert.Equal("A smaller partition wouldn't hold the " + (megabytes == 1024 ? "900 MB" : "1.4 GB") + " in it, and Loadout makes no bigger one for OPL. " + MakeRoom, news.Detail);
    }

    [Fact]
    public async Task ADiskWhosePartitionsStayInItsFirstPartSaysSo()
    {
        using var bay = OwnersDisk();
        bay.PartitionLimit = BayDiskLimit.SonySectors;
        bay.Partitions!.RemoveAll(partition => partition.Kind == FakePartitionKind.Gap);

        Assert.StartsWith(
            "The hard disk has no free piece of 512 MB in its first 128 GB, the part Sony's HDD Browser can read. Removing games", (await RefusedAsync(bay)).Detail,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AListThatEndsOffItsBoundaryStillOffersItsGap()
    {
        using var bay = OwnersDisk();
        bay.Partitions!.Insert(9, new FakePartition("PP.SLUS-20001..ODD", 5, FakePartitionKind.Game));
        bay.Partitions.RemoveAll(partition => partition is { Kind: FakePartitionKind.Gap, Megabytes: 1024 });

        var plan = await PlanAsync(bay);

        Assert.Equal([512], plan.Sizes);
        Assert.StartsWith("Bigger sizes don't fit on this hard disk now. ", plan.Question!.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLargestOneAndOneNothingWouldHoldSaySo()
    {
        using var bay = OwnersDisk();
        bay.Partitions![5] = new FakePartition("+OPL", 8192);
        Holds(bay, 100, 7000 * Mb, 8192, 7578);
        var news = await RefusedAsync(bay);
        Assert.Equal(("No other size fits OPL's files", "A smaller partition wouldn't hold the 7.4 GB in it, and Loadout makes no bigger one for OPL. " + MakeRoom), (news.Headline, news.Detail));
        news = await RefusedAsync(bay, fromMessage: true);
        Assert.Equal(("OPL's partition can't be bigger", "It is 8 GB, the biggest Loadout makes for OPL. " + MakeRoom), (news.Headline, news.Detail));

        bay.Partitions[5] = new FakePartition("+OPL", 128);
        news = await RefusedAsync(bay, wanted: 1024 * Mb, fromMessage: true);
        Assert.Equal("OPL's partition can't be made big enough", news.Headline);
        Assert.Equal("The biggest Loadout makes for OPL, 8 GB, is 458 MB too small for its files. " + MakeRoom, news.Detail);
        news = await RefusedAsync(bay, wanted: (1024 * Mb) + 1, fromMessage: true);
        Assert.StartsWith("The biggest Loadout makes for OPL, 8 GB, is 459 MB too small for its files. ", news.Detail, StringComparison.Ordinal);

        // A few MB over what 8 GB hold: never "they need 8 GB, and the biggest is 8 GB".
        Holds(bay, 100, 7000 * Mb, 8192, 8145);
        Assert.StartsWith("The biggest Loadout makes for OPL, 8 GB, is 1 MB too small for its files. ", (await RefusedAsync(bay)).Detail, StringComparison.Ordinal);

        // One made elsewhere is over the most Loadout gives.
        bay.Partitions[5] = new FakePartition("+OPL", 16384);
        Holds(bay, 100, 7000 * Mb, 16384, 9000);
        news = await RefusedAsync(bay);
        Assert.Equal(("No other size fits OPL's files", "A smaller partition wouldn't hold the 8.8 GB in it, and Loadout makes no bigger one for OPL. " + MakeRoom), (news.Headline, news.Detail));
        news = await RefusedAsync(bay, fromMessage: true);
        Assert.Equal(("OPL's partition can't be bigger", "It is 16 GB, and the biggest Loadout makes for OPL is 8 GB. " + MakeRoom), (news.Headline, news.Detail));
    }

    [Fact]
    public async Task AFileOrANameThatCantBeCopiedIsNamed()
    {
        using var bay = OwnersDisk();
        bay.PathSizes["hdd0:+OPL/ART/x%7Ey.iso"] = 1L << 32;
        var news = await RefusedAsync(bay);
        Assert.Equal("OPL's partition wasn't changed", news.Headline);
        Assert.Equal("Loadout Bay can't copy ART/x~y.iso: it is 4 GB or more. If you don't need it, delete it on the Files tab, then try again.", news.Detail);

        bay.PathSizes.Remove("hdd0:+OPL/ART/x%7Ey.iso");
        bay.PathFolders.Add("hdd0:+OPL/ART/DEEP");
        bay.PathFiles["hdd0:+OPL/ART/DEEP/" + new string('n', 260)] = [1];
        news = await RefusedAsync(bay);
        Assert.Equal("OPL's partition wasn't changed", news.Headline);
        Assert.Equal(
            "Loadout Bay can't copy a file or folder in ART/DEEP, because of its name. Rename or delete it on the PS2, with wLaunchELF, then try again.", news.Detail);
        bay.PathFiles.Remove("hdd0:+OPL/ART/DEEP/" + new string('n', 260));
        bay.PathFiles["hdd0:+OPL/" + new string('n', 260)] = [1];
        Assert.StartsWith("Loadout Bay can't copy a file or folder in the top folder of +OPL, because of its name. ", (await RefusedAsync(bay)).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherPs2AndAnotherPartitionThanThePageReadEndIt()
    {
        using var bay = OwnersDisk();
        var other = Snapshot(PlusOplInfo + "console_id=another\n" + Known);
        var refused = (await PlanAsync(bay, setup: other)).Refusal!;
        Assert.Equal(("Another PS2 answers at 127.0.0.1 now", true), (refused.News.Headline, refused.ReadAgain));

        // One whose Loadout Bay gives no ID can't be told from another.
        refused = (await PlanAsync(bay, setup: Snapshot(PlusOplInfo + Known))).Refusal!;
        Assert.Equal("This may be another PS2", refused.News.Headline);

        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var read = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync() };
        client.Dispose();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL7\n"u8.ToArray();
        refused = (await PlanAsync(bay, setup: read)).Refusal!;
        Assert.Equal(("Something in OPL's partition changed meanwhile", "Loadout changed nothing. Try again.", true), (refused.News.Headline, refused.News.Detail, refused.ReadAgain));

        bay.OplSettingUnreadable = true;
        Assert.Equal(FilesTexts.OplSettingHasNoPlace, (await PlanAsync(bay, setup: read)).Refusal!.News.Detail);
        bay.Partitions!.Add(new("+OPL7", 1024));
        Assert.Equal(FilesTexts.OplSettingUnread, (await PlanAsync(bay, setup: read)).Refusal!.News.Detail);

        // Which partition it uses isn't known then, so none is told as changed.
        read = read with { Info = read.Info with { OplPartition = "+OPL9" } };
        Assert.Equal(FilesTexts.OplSettingUnread, (await PlanAsync(bay, setup: read)).Refusal!.News.Detail);
        bay.OplSettingUnreadable = false;
        var info = bay.ConsoleInfo;
        foreach (var (lines, line) in new[] { ("opl_move=none\nopl_setting=lost\n", FilesTexts.OplChooseFirst), ("opl_move=later\n", FilesTexts.OplLoadoutTooOld) })
        {
            bay.ConsoleInfo = info + lines;
            Assert.Equal(line, (await PlanAsync(bay, setup: read)).Refusal!.News.Detail);
        }
    }

    [Fact]
    public async Task WhatThePageDidntKnowYetIsRefusedByTheSameLines()
    {
        using var bay = OwnersDisk();
        bay.PlaceSpaces["hdd0:+OPL"] = new BayPlaceSpace(128 * Mb, 0, 0, false, 0);
        Assert.Equal("Loadout couldn't read OPL's partition, +OPL.", (await RefusedAsync(bay)).Detail);

        bay.PartitionsOnApaJail = true;
        var news = await RefusedAsync(bay);
        Assert.Equal(("OPL's partition wasn't changed", FilesTexts.OplSharedDisk), (news.Headline, news.Detail));

        // Builds numbered dev.339 to dev.352 are of two lines, and the last without it was dev.350.
        foreach (var version in new[] { "0.12.0-dev.338", "0.12.0-dev.350" })
        {
            using var older = OwnersDisk(version);
            older.KnowsOplMove = false;
            Assert.Equal(FilesTexts.OplNeedsNewerBay, (await RefusedAsync(older)).Detail);
        }

        using var failing = OwnersDisk();
        failing.PathTreeStatus = _ => BayWire.StatusIo;
        news = await RefusedAsync(failing);
        Assert.Equal((CardNewsKind.Error, "Couldn't read OPL's partition"), (news.Kind, news.Headline));
        Assert.EndsWith(" Nothing was changed.", news.Detail, StringComparison.Ordinal);
    }

    // The record of a change that ended, with OPL on +OPL.
    private static FakeLoadoutBay After(int why, int removed)
    {
        var bay = OwnersDisk();
        bay.PathFolders.Add("hdd0:__common/OPL");
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\r\n"u8.ToArray();
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] =
            new FakeOplRecord("ab", false, "+OPL", "+OPL9", 1024, "2027-01-04", OplMoveEnd.Cancelled, (OplMoveWhy)why, why == 10 ? -5 : 0, removed, []).Format();
        return bay;
    }

    // After a write the disk refused, or where that can't be told or is something this Loadout doesn't know, the change is offered
    // again, as only a new one clears it, but its question warns first, of no more than is known: a power cut looks like 11.
    [Theory]
    [InlineData(10, "The hard disk refused a write the last time OPL's partition was changed, and may be failing. Back up your saves on Memory cards first. ")]
    [InlineData(11, "The last change of OPL's partition was cut short while a setting was saved. If the PS2 wasn't switched off just then, the hard disk may be failing: back up your saves on Memory cards first. ")]
    [InlineData(12, "Something went wrong the last time OPL's partition was changed, and the hard disk may be failing. Back up your saves on Memory cards first. ")]
    [InlineData(0, "")]
    [InlineData(3, "")]
    public async Task AfterADoubtTheQuestionWarnsFirst(int why, string warning)
    {
        using var bay = After(why, removed: 1);

        var plan = await PlanAsync(bay);

        Assert.True(plan.Question!.CancelIsDefault);
        foreach (var (kind, body) in new[] { (plan.Question.Kind, plan.Question.Body), (Shown(plan, 2).Kind, Shown(plan, 2).Body) })
        {
            Assert.Equal(warning.Length > 0 ? CardQuestionKind.Warn : CardQuestionKind.Question, kind);
            Assert.StartsWith(warning + "Your games and saves stay.", body, StringComparison.Ordinal);
        }
    }

    // The new change's record names an earlier one's partition no more, so the box says last that it is there: before "Your games and
    // saves stay" it would read as the one that is asked about.
    [Theory]
    [InlineData(0, 0, false, "Still there: +OPL9, the unfinished copy from the last change")]
    [InlineData(10, 0, false, "Still there: +OPL9, the unfinished copy from the last change")]
    [InlineData(0, 2, false, "Still there: +OPL9, from the last change that didn't finish")]
    [InlineData(0, 0, true, "Perhaps still there: +OPL9, the unfinished copy from the last change")]
    [InlineData(0, 1, false, null)]
    public async Task TheBoxTellsLastOfAnEarlierChangesPartitionThatIsThere(int why, int removed, bool waits, string? line)
    {
        using var bay = After(why, removed);
        bay.Partitions!.Add(new FakePartition("+OPL9", 128));
        bay.DiskChangeWaits = waits;

        var plan = await PlanAsync(bay);

        foreach (var items in new[] { plan.Question!.Items, Shown(plan, 2).Items })
        {
            Assert.Equal(line is null ? 3 : 4, items.Count);
            Assert.Equal(line ?? "Kept: +OPL, the old partition, as a backup", items[^1]);
        }

        Assert.DoesNotContain("+OPL9", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(why == 10 ? CardQuestionKind.Warn : CardQuestionKind.Question, plan.Question.Kind);
    }

    [Fact]
    public async Task OneThatIsGoneIsntToldOfAgain()
    {
        using var bay = After(0, removed: 0);
        Assert.DoesNotContain((await PlanAsync(bay)).Question!.Items, item => item.Contains("+OPL9", StringComparison.Ordinal));
    }

    // OPL uses another partition than the record says, so what the record says of its own two may not be so any more.
    [Fact]
    public async Task NorIsOneOfARecordThatOplLeftBehind()
    {
        using var bay = OwnersDisk();
        bay.Partitions!.Add(new FakePartition("+OPL9", 128));
        bay.ConsoleInfo += "opl_move=elsewhere|move|+OPL7|+OPL9|1024||cancelled|0|0|2|ab\n";
        Assert.DoesNotContain((await PlanAsync(bay)).Question!.Items, item => item.Contains("+OPL9", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhileAChangeRunsItSaysOnlyThatAndToWait()
    {
        using var bay = OwnersDisk();
        bay.PathFolders.Add("hdd0:__common/OPL");
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var read = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync() };
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", null, "ab", OplDisk.NoEarlier);

        var plan = await OplMovePlans.PlanAsync(client, new FilesContext(read, null, null), 0, false, NoMenus, null, CancellationToken.None);

        Assert.Null(plan.Question);
        Assert.Equal(
            (CardNewsKind.Info, "The PS2 is changing OPL's partition", "Wait until it's done, and leave the PS2 on."),
            (plan.Refusal!.News.Kind, plan.Refusal.News.Headline, plan.Refusal.News.Detail));
        Assert.True(bay.OplJobRuns);
    }

    // A record that can't be read doesn't block the change for good. The PS2 keeps it aside and begins.
    [Fact]
    public async Task ARecordThatCantBeReadIsNoReasonAgainstANewChange()
    {
        using var bay = After(0, removed: 1);
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();

        var plan = await PlanAsync(bay);

        Assert.Equal(("+OPL", "+OPL2", CardQuestionKind.Question), (plan.From, plan.To, plan.Question!.Kind));
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        Assert.Null(await client.MoveOplAsync(plan.To, 1024, plan.From, null, "ab", OplDisk.NoEarlier));
        Assert.True(bay.OplJobRuns);

        // Which partition OPL uses is known then, so that it is another one than the page read is told.
        using var second = After(0, removed: 1);
        second.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();
        using var other = await LoadoutBayClient.ConnectAsync(Host, second.Port);
        var read = Snapshot(string.Empty) with { Info = await other.GetConsoleInfoAsync() };
        other.Dispose();
        second.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL7\n"u8.ToArray();
        Assert.Equal(FilesTexts.OplChanged, (await PlanAsync(second, setup: read)).Refusal!.News);
    }

    [Theory]
    [InlineData("opl_move=unread\n", "0.12.0-dev.353", null)]
    [InlineData("opl_move=unread\n", "0.12.0", null)]
    [InlineData("opl_move=unread\n", "0.12.0-dev.352", FilesTexts.OplSettingUnread)]
    [InlineData("opl_move=unread\nopl_setting=unread\n", "0.12.0", FilesTexts.OplSettingUnread)]
    [InlineData("opl_move=unread\nopl_setting=lost\n", "0.12.0", FilesTexts.OplChooseFirst)]
    [InlineData("opl_move=unread\nopl_partition=\n", "0.12.0-dev.352", FilesTexts.OplSettingUnread)]
    [InlineData("opl_move=unread\nopl_partition=\n", "0.12.0-dev.353", SettingUnsure)]
    [InlineData("opl_move=unread\nopl_partition=\n", "0.12.0", SettingUnsure)]
    [InlineData("opl_move=unread\nopl_setting=unread\nopl_partition=\n", "0.12.0", FilesTexts.OplSettingUnread)]
    [InlineData("opl_move=later\n", "0.12.0", FilesTexts.OplLoadoutTooOld)]
    [InlineData("opl_move=ended|copy|+OPL|+OPL2|0||done|0|0|0|ab\n", "0.12.0", FilesTexts.OplLoadoutTooOld)]
    [InlineData("opl_move=ended|move|+OPL|+OPL2|0||paused|0|0|0|ab\n", "0.12.0", FilesTexts.OplLoadoutTooOld)]
    [InlineData("opl_move=later\nopl_setting=unread\n", "0.12.0", FilesTexts.OplLoadoutTooOld)]
    public void ARecordThatCantBeReadTurnsItOffOnlyWhereTheSettingWasntReadEither(string lines, string version, string? off)
    {
        var setup = Snapshot(PlusOplInfo + lines) with { BayVersion = version };
        Assert.Equal(off, OplMovePlans.Off(Disk("+OPL", "+OPL2"), setup, false, false, false));

        // On a disk with +OPL alone, by which Loadout Bay goes, it stays off without a word of switching off and on.
        Assert.Equal(
            off == FilesTexts.OplSettingUnread && setup.HasOplPartition ? FilesTexts.OplSettingHasNoPlace : off, OplMovePlans.Off(Disk("+OPL"), setup, false, false, false));
    }

    // The setting was read and names no partition Loadout Bay is sure of: switching the PS2 off and on wouldn't change that.
    private const string SettingUnsure = "OPL's setting on the hard disk isn't written as Loadout knows it, so Loadout leaves OPL's partitions as they are.";

    // Loadout Bay goes by +OPL while the setting can't be read, which after a change has the saves of before it: Memory cards would copy those.
    [Fact]
    public void WhereOplsFilesAreCantBeToldNobodyIsSentToMemoryCards()
    {
        const string Once =
            "Loadout changes nothing. Switch the PS2 off and on, start Loadout Bay, then connect. Until then Loadout shows what is in +OPL, which may be older.";
        var news = FilesTexts.OplPartitionNotRead(again: false, "+OPL2");
        Assert.Equal((CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files", Once), (news.Kind, news.Headline, news.Detail));
        Assert.Equal(
            Once + " If this comes back, the hard disk may be failing: open +OPL2 on the Files tab and copy its VMC folder to this PC. Your saves are in it.",
            FilesTexts.OplPartitionNotRead(again: true, "+OPL2").Detail);
        Assert.Equal(
            Once + " If this comes back, the hard disk may be failing: open each partition whose name begins with +OPL on the Files tab and copy its VMC folder to this PC. Your saves are in one of them.",
            FilesTexts.OplPartitionNotRead(again: true, null).Detail);
    }

    [Fact]
    public void AChangeCutAtItsLastStepSaysWhatCanBeDone()
    {
        var news = FilesTexts.OplCutAtItsLastStep(OplMoveRecord.Parse("ended|move|+OPL|+OPL2|1024||cancelled|0|0|2|ab"));
        Assert.Equal(
            (CardNewsKind.Warn, "OPL still uses its old partition",
                "The change was cut short at its last step. The new partition, +OPL2, is ready: switch OPL to it, or right-click it to remove it."),
            (news.Kind, news.Headline, news.Detail));
    }

    [Fact]
    public void ALaterLoadoutBaysWordsAskForANewerLoadoutNeverForThePs2sSwitch()
    {
        Assert.Equal("This Loadout is older than the PS2's Loadout Bay: update Loadout.", FilesTexts.OplLoadoutTooOld);
        Assert.DoesNotContain("Switch the PS2 off", FilesTexts.OplLoadoutTooOld, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lost", FilesTexts.OplChooseFirst)]
    [InlineData("unread", FilesTexts.OplSettingUnread)]
    [InlineData("a later word", FilesTexts.OplLoadoutTooOld)]
    public void WithoutOplsSettingItsSizeIsntChanged(string word, string line) =>
        Assert.Equal(line, OplMovePlans.Off(Disk("+OPL", "+OPL2"), Snapshot(PlusOplInfo + Known + "opl_setting=" + word + "\n"), false, false, false));

    // Loadout offers no choice there, so nothing sends a person to it.
    [Fact]
    public void OnASharedDiskALostSettingLeadsToNoChoice() => Assert.Equal(
        FilesTexts.OplSharedDisk, OplMovePlans.Off(Disk("+OPL") with { ApaJail = true }, Snapshot(PlusOplInfo + Known + "opl_setting=lost\n"), false, false, false));

    // ---- Off ----

    [Fact]
    public void TheControlsLineIsTheFirstThatHolds()
    {
        var disk = Disk("+OPL");
        const string Cut = "opl_move=stopped|move|+OPL|+OPL2|1024||moving|0|0|0|ab\n";
        static SetupSnapshot Setup(string more, string partition = "+OPL") =>
            Snapshot(PlusOplInfo.Replace("opl_partition=+OPL", "opl_partition=" + partition, StringComparison.Ordinal) + more);

        Assert.Null(OplMovePlans.Off(disk, Setup(Known), false, false, false));

        // Each holds with all that come after it, in this order.
        const string NotRead = "opl_move=unread\nopl_setting=unread\n";
        Assert.Equal(FilesTexts.OplWaitForJob, OplMovePlans.Off(null, Setup(NotRead), true, true, true, true, true, true));
        Assert.Equal(FilesTexts.OplSettingUnread, OplMovePlans.Off(null, Setup(NotRead), true, false, true, true, true, true));
        Assert.Equal(FilesTexts.OplWaitForInstall, OplMovePlans.Off(null, Setup(Cut), true, false, true, false, true, true));
        Assert.Equal(FilesTexts.OplSaveSetupFirst, OplMovePlans.Off(null, Setup(Cut), false, false, true, false, true, true));
        Assert.Equal(ListUnread, OplMovePlans.Off(null, Setup(Cut), false, false, false, false, true, true));
        Assert.Equal(FilesTexts.OplSharedDisk, OplMovePlans.Off(disk with { ApaJail = true }, Setup(Cut, "__common"), false, false, false, true, true, true));
        Assert.Equal(
            "OPL keeps its files in a folder of __common, which other programs share, so Loadout doesn't move them.",
            OplMovePlans.Off(disk, Setup(Cut, "__common"), false, false, false, true, true, true));
        Assert.Equal("Repair the hard disk's list of games first.", OplMovePlans.Off(null, Setup(Cut), false, false, false, true, true, true));
        Assert.Equal("Loadout couldn't read OPL's partition, +OPL.", OplMovePlans.Off(disk, Setup(Cut), false, false, false, false, true, true));
        Assert.Equal("First answer the message above.", OplMovePlans.Off(disk, Setup(Cut), false, false, false, waits: true));
        Assert.Equal("First answer the message above.", OplMovePlans.Off(disk, Setup(Known), false, false, false, waits: true));

        // A change that isn't settled has a message only where its settle left something to answer.
        Assert.Equal(
            "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first.", OplMovePlans.Off(disk, Setup(Cut), false, false, false));
        Assert.Equal(FilesTexts.OplNoPartition, OplMovePlans.Off(disk, Setup(Known, string.Empty), false, false, false));
        Assert.Equal(FilesTexts.OplNeedsNewerBay, OplMovePlans.Off(disk, Setup(string.Empty), false, false, false));
        Assert.Equal(FilesTexts.OplNoPartition, OplMovePlans.Off(Disk("+OPL2"), Setup(Known), false, false, false));
    }

    private const string ListUnread = "Loadout couldn't read the hard disk's list of games. Connect again to try once more.";

    // Without the hard disk's list the line says which of three it is.
    [Fact]
    public void WithoutTheDisksListTheLineSaysWhy()
    {
        const string NoDisk = "romver=0160EC20020319\nhdd_boot=unknown\n";
        const string TimedOut = "Loadout Bay did not answer within 30 seconds.";
        string? Off(string info, string? error = null) => OplMovePlans.Off(null, Snapshot(info), false, false, false, listError: error);

        Assert.Equal("Loadout found no hard disk in the PS2 that it can use.", Off(NoDisk));

        // An older Loadout Bay has no such list, or can't read it either, and says nothing of the last change.
        Assert.Equal("The Loadout Bay on the PS2 is too old for this. Update it first.", Off(PlusOplInfo));
        Assert.Equal(FilesTexts.OplNeedsNewerBay, Off(PlusOplInfo, "This Loadout Bay is too old to show the PS2's files. Update Loadout Bay."));
        Assert.Equal(FilesTexts.OplNeedsNewerBay, Off(NoDisk, TimedOut));
        Assert.Equal(FilesTexts.OplNeedsNewerBay, OplMovePlans.Off(Disk(), Snapshot(NoDisk), false, false, false));
        Assert.Equal(FilesTexts.OplNeedsNewerBay, OplMovePlans.Off(null, Snapshot(NoDisk), false, false, false, mustRepair: true));

        // A newer one says nothing of it only where it couldn't use the disk, which isn't its age.
        var now = Snapshot(NoDisk) with { BayVersion = "0.12.0-dev.353" };
        Assert.Equal("Loadout couldn't read the hard disk's list of games. " + TimedOut + " Connect again to try once more.", OplMovePlans.Off(null, now, false, false, false, listError: TimedOut));
        Assert.Equal(FilesTexts.OplNoHardDisk, OplMovePlans.Off(null, now, false, false, false));
        Assert.Equal(ListUnread, OplMovePlans.Off(Disk("+OPL"), now, false, false, false));

        Assert.Equal("Loadout couldn't read the hard disk's list of games. " + TimedOut + " Connect again to try once more.", Off(PlusOplInfo + Known, TimedOut));
        Assert.Equal(ListUnread, Off(PlusOplInfo + Known));
        Assert.Equal(ListUnread, Off(NoDisk + Known));

        // The list was read, or needs a repair: an error of before says nothing.
        Assert.Null(OplMovePlans.Off(Disk("+OPL"), Snapshot(PlusOplInfo + Known), false, false, false, listError: TimedOut));
        Assert.Equal(FilesTexts.RepairFirst, OplMovePlans.Off(null, Snapshot(PlusOplInfo + Known), false, false, false, mustRepair: true, listError: TimedOut));
    }

    // Minor 6: a partition OPL's setting names, or OPL had, is told as gone, not as one that OPL still makes.
    [Theory]
    [InlineData("+OPL2", Known, true)]
    [InlineData("+OPL", "opl_move=ended|move|+OPL|+OPL2|1024||cancelled|0|0|1|ab\n", true)]
    [InlineData("+OPL", "opl_move=ended|switch|+OPL2|+OPL|0||done|0|0|0|ab\n", true)]
    [InlineData("+OPL", "opl_move=elsewhere|move|+OPL5|+OPL2|1024||done|0|0|0|ab\nopl_left=+OPL|\n", true)]
    [InlineData("+OPL", "opl_move=elsewhere|move|+OPL5|+OPL2|1024||done|0|0|0|ab\n", false)]
    [InlineData("+OPL", Known, false)]
    public void APartitionOplHadIsToldAsGone(string partition, string lines, bool gone)
    {
        var setup = Snapshot(PlusOplInfo.Replace("opl_partition=+OPL", "opl_partition=" + partition, StringComparison.Ordinal) + lines);

        Assert.Equal(
            gone ? "OPL's partition, " + partition + ", isn't on this hard disk any more. OPL makes a new, empty one the next time it lists games from the hard disk."
                : "OPL has no partition on this hard disk yet. It makes one the first time it lists games from the hard disk. Open that list once, then connect.",
            OplMovePlans.Off(Disk("+OPL7"), setup, false, false, false));
    }

    // ---- The words' figures ----

    [Theory]
    [InlineData(3_999_999, "3.8 MB")]
    [InlineData(899L << 20, "890 MB")]
    [InlineData(99L << 20, "99 MB")]
    [InlineData((12L << 20) + 900_000, "12 MB")]
    [InlineData((10L << 20) - 1, "9.9 MB")]
    [InlineData(1L << 20, "1 MB")]
    [InlineData((8L << 30) - 1, "7.9 GB")]
    [InlineData(1L << 30, "1 GB")]
    [InlineData(0, "0 KB")]
    public void FreeRoomIsNeverPromisedTooHigh(long bytes, string text) => Assert.Equal(text, FilesTexts.RoomLeft(bytes));
}
