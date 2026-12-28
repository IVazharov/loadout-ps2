using System.Text;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>
/// The OPL settings of several games changed at once. Each file is somebody's work of years: only the lines touched change, no game gets another's
/// file, none is made anew where the old one couldn't be read, and a change that stopped in the middle says how far it came and can be made again.
/// </summary>
public sealed class SettingsOfSeveralTests
{
    private const string Host = "127.0.0.1";

    private const string One = "Title=One\r\n$Compatibility=33\r\n$VMC_0=SLUS_200.01_0\r\n$DMA=2\r\n# mine\r\n";

    private const string Three = " odd line\r\n$GSM=1\r\n$DMA=7\r\n$VMC_0=shared\r\n";

    // Mode 3 on, mode 6 off.
    private static readonly SettingsChange Modes = new(0b0010_0100, 0b0000_0100, null);

    [Fact]
    public async Task OnlyWhatIsTouchedChangesInEachGamesOwnFile()
    {
        using var bay = Bay();
        var steps = new List<int>();
        var result = await Change(bay, Modes, new Steps(steps));

        Assert.Equal("Title=One\r\n$Compatibility=5\r\n$VMC_0=SLUS_200.01_0\r\n$DMA=2\r\n# mine\r\n", File(bay, 1));
        Assert.Equal("$Compatibility=4\r\n", File(bay, 2));
        Assert.Equal(" odd line\r\n$GSM=1\r\n$DMA=7\r\n$VMC_0=shared\r\n$Compatibility=4\r\n", File(bay, 3));
        Assert.Equal([("One", 5, 2), ("Two", 4, 7), ("Three", 4, 7)], result.Done.Select(done => (done.Game.Title, (int)done.Now.Modes, done.Now.Dma)));
        Assert.Empty(result.Failed);
        Assert.Null(result.Stopped);
        Assert.Equal([1, 2, 3], steps);
        Assert.Equal(1, bay.Commands.Count(command => command == BayWire.CommandHello));
    }

    // A value Loadout wouldn't write, in a line nobody touched, stays as it is.
    [Fact]
    public async Task ATransferAloneLeavesTheModesLine()
    {
        using var bay = Bay();
        bay.Files[Key(1)] = "$Compatibility=0005\r\n$DMA=3\r\n"u8.ToArray();
        await Change(bay, new SettingsChange(0, 0, 0));
        Assert.Equal("$Compatibility=0005\r\n$DMA=0\r\n", File(bay, 1));
        Assert.Equal("$DMA=0\r\n", File(bay, 2));
        Assert.Equal(" odd line\r\n$GSM=1\r\n$DMA=0\r\n$VMC_0=shared\r\n", File(bay, 3));
    }

    [Fact]
    public async Task NothingIsWrittenWhereTheFileSaysSoAlready()
    {
        using var bay = Bay();
        bay.Files[Key(1)] = "$Compatibility=4\r\n"u8.ToArray();
        bay.Files[Key(3)] = "$DMA=7\r\n$Compatibility=68\r\n"u8.ToArray();
        var result = await Change(bay, Modes);
        Assert.Equal(3, result.Done.Count);
        Assert.Equal(1, Writes(bay));
        Assert.Equal("$DMA=7\r\n$Compatibility=68\r\n", File(bay, 3));

        await Change(bay, Modes);
        Assert.Equal(1, Writes(bay));
    }

    // Taken for a game without settings, it would get a new file with the modes alone.
    [Fact]
    public async Task AFileThatCantBeReadStaysAsItIsAndTheOthersGoOn()
    {
        using var bay = Bay();
        bay.FailReads("Cfg/SLUS_200.01.cfg", 20);
        var result = await Change(bay, Modes);
        Assert.Equal(One, File(bay, 1));
        Assert.Equal(["Two", "Three"], result.Done.Select(done => done.Game.Title));
        var failed = Assert.Single(result.Failed);
        Assert.Equal("One", failed.Game.Title);
        Assert.Equal(BayWire.DescribeStatus(BayWire.StatusIo), failed.Reason);
        Assert.Null(result.Stopped);
        Assert.Equal(2, Writes(bay));
    }

    [Fact]
    public async Task AFileThatCantBeWrittenStaysAsItIs()
    {
        using var bay = Bay();
        bay.FileWriteStatus = BayWire.StatusNoSpace;
        var result = await Change(bay, Modes);
        Assert.Empty(result.Done);
        Assert.Equal(3, result.Failed.Count);
        Assert.Equal((One, null, Three), (File(bay, 1), File(bay, 2), File(bay, 3)));
    }

    // The connection goes at the second game: before its file is there, or with its new name given and the answer lost.
    [Theory]
    [InlineData(BayWire.CommandFileList, 1, false, -1)]
    [InlineData(BayWire.CommandFileWrite, 1, false, 0)]
    [InlineData(BayWire.CommandFileWrite, 2, false, 1)]
    [InlineData(BayWire.CommandFileCommit, 2, false, 1)]
    [InlineData(BayWire.CommandFileCommit, 2, true, 1)]
    [InlineData(BayWire.CommandFileRead, 2, false, 2)]
    public async Task ALostConnectionSaysHowFarItCameAndSavingAgainDoesNoHarm(uint command, int request, bool afterDoing, int done)
    {
        using var bay = Bay();
        (bay.HangUpOn, bay.HangUpAfterDoing) = ((command, request), afterDoing);
        if (done < 0)
        {
            var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => Change(bay, Modes));
            Assert.Equal(0, lost.Status);
        }
        else
        {
            var result = await Change(bay, Modes);
            Assert.Equal(Rows().Take(done).Select(game => game.Title), result.Done.Select(each => each.Game.Title));
            Assert.Empty(result.Failed);
            Assert.Equal(0, Assert.IsType<LoadoutBayException>(result.Stopped, exactMatch: false).Status);
        }

        Assert.Equal(Three, File(bay, 3));
        Assert.Equal(done >= 1 ? One.Replace("33", "5", StringComparison.Ordinal) : One, File(bay, 1));

        bay.HangUpOn = null;
        var again = await Change(bay, Modes);
        Assert.Equal((3, 0, null), (again.Done.Count, again.Failed.Count, again.Stopped));
        Assert.Equal(One.Replace("33", "5", StringComparison.Ordinal), File(bay, 1));
        Assert.Equal("$Compatibility=4\r\n", File(bay, 2));
        Assert.Equal(Three + "$Compatibility=4\r\n", File(bay, 3));
        Assert.DoesNotContain(bay.Files.Keys, key => key.Name.EndsWith(".part", StringComparison.Ordinal));
    }

    // Loadout Bay takes the old file away just before the new one gets its name. After a power cut between the two the settings are there only as
    // their .part: saved once more without a Connect first, they would be taken for none, and the other lines go with them.
    [Theory]
    [InlineData("several")]
    [InlineData("one")]
    [InlineData("card")]
    public async Task SettingsThatOnlyAnUnfinishedWriteKeepsAreNotTakenForNone(string by)
    {
        using var bay = Bay();
        bay.Files.Remove(Key(1));
        bay.Files[(BayFolder.Cfg, "SLUS_200.01.cfg.part")] = Encoding.ASCII.GetBytes(One.Replace("$VMC_0=SLUS_200.01_0\r\n", string.Empty, StringComparison.Ordinal));
        Assert.True(DiscId.TryParse("SLUS-20001", out var id));
        switch (by)
        {
            case "several":
                await Change(bay, Modes);
                break;
            case "one":
                await BayGameChanges.SaveSettingsAsync(bay.Listed, Host, id, 5, 2, bay.Port);
                break;
            default:
                using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
                {
                    var plan = Assert.Single(await BayMemoryCards.PlanAsync(client, [id]));
                    await BayMemoryCards.GiveCardAsync(client, plan, 8, replaceExisting: false, new HashSet<string>(), DateTimeOffset.Now);
                }

                break;
        }

        Assert.Equal(
            by == "card" ? "Title=One\r\n$Compatibility=33\r\n$DMA=2\r\n# mine\r\n$VMC_0=SLUS_200.01_0\r\n" : "Title=One\r\n$Compatibility=5\r\n$DMA=2\r\n# mine\r\n",
            File(bay, 1));
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_200.01.cfg.part")));
    }

    // Put back and then left with nothing but the defaults: neither name stays.
    [Fact]
    public async Task SettingsPutBackAndClearedLeaveNothing()
    {
        using var bay = Bay();
        bay.Files[(BayFolder.Cfg, "SLUS_200.02.cfg.part")] = "$Compatibility=4\r\n"u8.ToArray();
        var result = await Change(bay, new SettingsChange(0b100, 0, null));
        Assert.Empty(result.Failed);
        Assert.DoesNotContain(bay.Files.Keys, key => key.Name.StartsWith("SLUS_200.02", StringComparison.Ordinal));
    }

    // One cut short is no file: a game's first settings, whose write stopped. The change makes them.
    [Fact]
    public async Task AWriteCutShortIsNoSettings()
    {
        using var bay = Bay();
        bay.Files[(BayFolder.Cfg, "SLUS_200.02.cfg.part")] = "$Compatibi"u8.ToArray();
        await Change(bay, Modes);
        Assert.Equal("$Compatibility=4\r\n", File(bay, 2));
    }

    // As OPL's own game settings do: with nothing but its defaults left there is no file, and one with other lines stays.
    [Fact]
    public async Task BackToTheDefaultsLeavesNoEmptyFile()
    {
        using var bay = Bay();
        bay.Files[Key(1)] = "$Compatibility=33\r\n"u8.ToArray();
        await Change(bay, new SettingsChange(0xFF, 0, 7));
        Assert.Null(File(bay, 1));
        Assert.Null(File(bay, 2));
        Assert.Equal(" odd line\r\n$GSM=1\r\n$DMA=7\r\n$VMC_0=shared\r\n", File(bay, 3));
        Assert.Equal((0, 1), (Writes(bay), bay.Commands.Count(command => command == BayWire.CommandFileDelete)));
    }

    // Two copies of a disc have one file: one write, both changed.
    [Fact]
    public async Task TwoCopiesOfADiscAreChangedAtOnce()
    {
        using var bay = Bay();
        var rows = Rows();
        var result = await BayGameChanges.ChangeSettingsAsync(bay.Listed, Host, [rows[1], rows[1] with { PartitionName = "PP.SLUS-20002.HDL.COPY" }], Modes, port: bay.Port);
        Assert.Equal(["PP.SLUS-20002.HDL.Two", "PP.SLUS-20002.HDL.COPY"], result.Done.Select(done => done.Game.PartitionName));
        Assert.Equal(1, Writes(bay));
    }

    [Fact]
    public async Task AnotherPs2OrAGameWithAnotherFileGetsNothing()
    {
        using var bay = Bay();
        await Assert.ThrowsAsync<OtherPs2Exception>(() => BayGameChanges.ChangeSettingsAsync(ListedPs2.WithoutOpl(Host, "another"), Host, Rows(), Modes, port: bay.Port));
        await Assert.ThrowsAsync<ArgumentException>(() => BayGameChanges.ChangeSettingsAsync(bay.Listed, Host, [Rows()[0], Rows()[1] with { Startup = "slus_200.02" }], Modes, port: bay.Port));
        Assert.Equal(0, Writes(bay));
        Assert.Equal((One, null, Three), (File(bay, 1), File(bay, 2), File(bay, 3)));
    }

    [Theory]
    [InlineData(0b0010_0100, 0b0000_0100, 7, "Mode 3 on, mode 6 off, transfer UDMA 4")]
    [InlineData(0b1000_0001, 0b1000_0001, null, "Mode 1 on, mode 8 on")]
    [InlineData(0, 0, 2, "Transfer MDMA 2")]
    [InlineData(0, 0, null, "")]
    public void AChangeSaysWhatItDoes(int touched, int modes, int? dma, string text)
    {
        var change = new SettingsChange((byte)touched, (byte)modes, dma);
        Assert.Equal(text, change.Text);
        Assert.Equal(text.Length == 0, change.IsNone);
    }

    [Fact]
    public void WhereTheyDifferItSaysInHowMany()
    {
        // Mode 1 on in all, mode 2 in one, mode 3 in none; transfer UDMA 4 twice, MDMA 2 once.
        var all = new SeveralSettings([new(0b011, 7), new(0b001, 7), new(0b001, 2)]);
        Assert.Equal([true, null, false], new[] { all.Mode(0), all.Mode(1), all.Mode(2) });
        Assert.Equal(["", "On in 1 of 3 games.", ""], new[] { all.ModeTip(0), all.ModeTip(1), all.ModeTip(2) });
        Assert.Equal((null, "Mixed", "UDMA 4 in 2 of 3 games, MDMA 2 in 1."), (all.Dma, all.DmaPlaceholder, all.DmaTip));

        // One whose settings aren't known: nothing holds for all.
        var some = new SeveralSettings([new(0b001, 7), null, new(0b001, 7)]);
        Assert.Equal([null, null], new[] { some.Mode(0), some.Mode(1) });
        Assert.Equal(["On in 2 of 3 games. Not known for 1.", "Off in 2 of 3 games. Not known for 1."], new[] { some.ModeTip(0), some.ModeTip(1) });
        Assert.Equal((null, "Not known", "UDMA 4 in 2 of 3 games. Not known for 1."), (some.Dma, some.DmaPlaceholder, some.DmaTip));

        // A saved list knows none.
        var none = new SeveralSettings([null, null]);
        Assert.Equal((null, "Not known for these games."), (none.Mode(0), none.ModeTip(0)));
        Assert.Equal((null, "Not known", "Not known for these games."), (none.Dma, none.DmaPlaceholder, none.DmaTip));

        var same = new SeveralSettings([new(0, 2), new(0, 2)]);
        Assert.Equal((2, string.Empty, string.Empty), (same.Dma, same.DmaPlaceholder, same.DmaTip));
    }

    [Fact]
    public void TheResultSaysWhichWereNotChanged()
    {
        var rows = Rows();
        (InstalledGameRow, OplModes)[] done = [(rows[0], new(4, 7)), (rows[2], new(4, 7))];
        (bool, string, string) Said(SettingsChanged<InstalledGameRow> result, int games) => GamesTexts.Changed(result, Modes, games, game => game.Title, GamesTexts.Ps2Stopped);

        Assert.Equal((true, "Changed 2 games", "Mode 3 on, mode 6 off."), Said(new(done, [], null), 2));
        Assert.Equal((true, "Changed 1 game", "Mode 3 on, mode 6 off."), Said(new([done[0]], [], null), 1));
        Assert.Equal((false, "Changed 2 of 3 games", "Not changed: Two. The file couldn't be read."), Said(new(done, [(rows[1], "the file couldn't be read")], null), 3));
        Assert.Equal((false, "No game was changed", "Not changed: One, Two. The PS2 is full."), Said(new([], [(rows[0], "the PS2 is full"), (rows[1], "The PS2 is full.")], null), 2));
        Assert.Equal((false, "No game was changed", "Not changed: One, Two. Logs has the reasons."), Said(new([], [(rows[0], "why"), (rows[1], "why else")], null), 2));
        Assert.Equal((false, "Changed 2 of 12 games", "The PS2 stopped answering. Connect again, then save once more."), Said(new(done, [(rows[1], "why")], new IOException()), 12));
        Assert.Equal((false, "No game was changed", "The PS2 stopped answering. Connect again, then save once more."), Said(new([], [], new IOException()), 12));
    }

    [Fact]
    public void TheQuestionNamesTheChangeAndWhatIsLeftOut()
    {
        Assert.Equal(("Change 12 games?", "Mode 3 on, mode 6 off. Everything else stays as each game has it.", "_Change 12 games"), GamesTexts.ChangeQuestion(Modes, 12, []));
        Assert.Equal(("Change 1 game?", "Mode 3 on, mode 6 off. Everything else stays as each game has it. Not for Burnout 3, Okami.", "_Change 1 game"), GamesTexts.ChangeQuestion(Modes, 1, [new("Burnout 3", WhyLeftOut.OtherFile), new("Okami", WhyLeftOut.OtherFile)]));

        // Ctrl+A takes an unfinished install along: it is left out by itself, and the question says why, as it does for several of them.
        string Asked(params LeftOutGame[] left) => GamesTexts.ChangeQuestion(Modes, 12, left).Body["Mode 3 on, mode 6 off. Everything else stays as each game has it. ".Length..];
        Assert.Equal("Not for TEST: its install is incomplete.", Asked(new LeftOutGame("TEST", WhyLeftOut.Incomplete)));
        Assert.Equal("Not for Burnout 3. Not for TEST, ICO: their installs are incomplete.",
            Asked(new("TEST", WhyLeftOut.Incomplete), new("Burnout 3", WhyLeftOut.OtherFile), new("ICO", WhyLeftOut.Incomplete)));
    }

    // The heading's tooltip has the reasons, those left out for the same one together; and where none is left the panel says why itself.
    [Fact]
    public void WhyGamesAreLeftOutIsSaid()
    {
        LeftOutGame test = new("TEST", WhyLeftOut.Incomplete), ico = new("ICO", WhyLeftOut.Incomplete), burnout = new("Burnout 3", WhyLeftOut.OtherFile);
        Assert.Equal((string.Empty, null), (GamesTexts.NotFor([]), GamesTexts.NotForTip([])));
        Assert.Equal("Not for TEST, Burnout 3.", GamesTexts.NotFor([test, burnout]));
        Assert.Equal("TEST\nAn incomplete install can't be changed. Installing the game again replaces it.", GamesTexts.NotForTip([test]));
        Assert.Equal(
            "TEST\nICO\nIncomplete installs can't be changed. Installing the games again replaces them.\n\nBurnout 3\n" + OplGameSettings.OtherFile,
            GamesTexts.NotForTip([test, burnout, ico]));
        Assert.Equal("Incomplete installs can't be changed. Installing the games again replaces them.", GamesTexts.NoneCanBeChanged([test, ico]));
        Assert.Equal(GamesTexts.OtherFiles, GamesTexts.NoneCanBeChanged([burnout, burnout]));
        Assert.Equal("None of these games can be changed. Select one of them to see why.", GamesTexts.NoneCanBeChanged([test, burnout]));

        var rows = Rows();
        Assert.Equal(
            [null, WhyLeftOut.Incomplete, WhyLeftOut.OtherFile, WhyLeftOut.Unreadable, WhyLeftOut.OtherName],
            new[]
            {
                rows[0], rows[0] with { Incomplete = true }, rows[0] with { Startup = "slus_200.01" }, rows[0] with { Title = BayGame.UnreadableTitle }, rows[0] with { PartitionName = "PP.HDL.One" },
            }.Select(GamesTexts.WhyNot));
    }

    // "Its partitions are deleted": what is a partition, and are my saves in it?
    [Fact]
    public void TheQuestionBeforeARemovalSaysThatTheSavesStay()
    {
        Assert.Equal(
            "They are deleted from the PS2's hard disk for good: to play one again, install it again. Memory cards stay, with their saves. "
                + "Loadout then asks whether to delete their artwork and OPL settings too.",
            GamesTexts.RemoveBody(one: false, whole: true));
        Assert.Equal(
            "It is deleted from the PS2's hard disk for good: to play it again, install it again. Memory cards stay, with their saves. "
                + "Loadout then asks whether to delete its artwork and OPL settings too.",
            GamesTexts.RemoveBody(one: true, whole: true));
        Assert.Equal("It is deleted from the PS2's hard disk for good: to play it again, install it again.", GamesTexts.RemoveBody(one: true, whole: false));
    }

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(disk: new BayFreeSpace(1_000_000, 500_000));
        bay.Files[Key(1)] = Encoding.ASCII.GetBytes(One);
        bay.Files[Key(3)] = Encoding.ASCII.GetBytes(Three);
        return bay;
    }

    private static InstalledGameRow[] Rows() =>
        [Row(1, "One"), Row(2, "Two"), Row(3, "Three")];

    private static InstalledGameRow Row(int at, string title) =>
        new($"PP.SLUS-2000{at}.HDL.{title}", title, $"SLUS-2000{at}", 0, 0x40, 4, 0x14, 1) { Startup = $"SLUS_200.0{at}" };

    private static Task<SettingsChanged<InstalledGameRow>> Change(FakeLoadoutBay bay, SettingsChange change, IProgress<int>? progress = null) =>
        BayGameChanges.ChangeSettingsAsync(bay.Listed, Host, Rows(), change, progress, bay.Port);

    private static (BayFolder, string) Key(int game) => (BayFolder.Cfg, $"SLUS_200.0{game}.cfg");

    private static string? File(FakeLoadoutBay bay, int game) => bay.Files.TryGetValue(Key(game), out var content) ? Encoding.ASCII.GetString(content) : null;

    private static int Writes(FakeLoadoutBay bay) => bay.Commands.Count(command => command == BayWire.CommandFileCommit);

    private sealed class Steps(List<int> steps) : IProgress<int>
    {
        public void Report(int value) => steps.Add(value);
    }
}
