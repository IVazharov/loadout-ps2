using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>OPL's setting lost, and OPL given its partition again (<see cref="OplChoices"/>, OPL_SWITCH's choice).</summary>
public sealed class OplChoiceTests
{
    private const string Id = "0123456789abcdef";

    private static readonly DateOnly Day = new(2027, 1, 4);

    private static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => await LoadoutBayClient.ConnectAsync(Host, bay.Port);

    // conf_hdd.cfg with another file's bytes, and a second partition with OPL's folders.
    private static FakeLoadoutBay LostDisk()
    {
        var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "\u0001\u0002somebody's"u8.ToArray();
        bay.Partitions!.Add(new FakePartition("+OLD", 512));
        bay.PathFolders.UnionWith(["hdd0:+OLD", "hdd0:+OLD/CFG"]);
        bay.PathFiles["hdd0:+OLD/CFG/a.cfg"] = [1];
        return bay;
    }

    private static async Task<OplChoicePlan> PlanAsync(FakeLoadoutBay bay, string? last = null, SetupSnapshot? setup = null, CancellationToken token = default)
    {
        using var client = await ConnectAsync(bay);
        var read = setup ?? Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync(CancellationToken.None) };
        var before = bay.PathFiles.Keys.Order(StringComparer.Ordinal).ToList();
        var plan = await OplChoices.PlanAsync(client, new FilesContext(read, null, null), last, null, token);
        Assert.True(plan.Question is null != plan.Refusal is null);
        Assert.Equal(before, bay.PathFiles.Keys.Order(StringComparer.Ordinal));
        return plan;
    }

    // ---- What CONSOLE_INFO tells ----

    [Theory]
    [InlineData("", OplSetting.Named, false)]
    [InlineData("opl_setting=lost\n", OplSetting.Lost, true)]
    [InlineData("opl_setting=unread\n", OplSetting.Unread, false)]
    [InlineData("opl_setting=another word\n", OplSetting.Unknown, false)]
    public void OnlyASettingThatIsLostIsChosenAgain(string line, OplSetting setting, bool offered)
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\n" + line);

        Assert.Equal((setting, offered), (info.OplSetting, OplChoices.IsOffered(info)));
    }

    [Fact]
    public async Task ASettingIsLostOnlyWhereSomethingTellsOfOne()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        Assert.Equal(OplSetting.Named, (await client.GetConsoleInfoAsync()).OplSetting);

        // OPL without a setting uses +OPL, and asks nothing: nothing is lost.
        bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);
        Assert.Equal(OplSetting.Named, (await client.GetConsoleInfoAsync()).OplSetting);

        bay.PathFiles[FakeLoadoutBay.OplLostPath] = [1];
        Assert.Equal(OplSetting.Lost, (await client.GetConsoleInfoAsync()).OplSetting);
        bay.OplSettingUnreadable = true;
        Assert.Equal(OplSetting.Unread, (await client.GetConsoleInfoAsync()).OplSetting);
    }

    // ---- The question ----

    // What OPL shows without its setting depends on how it is lost: no partition at all, or the old one with older saves.
    private const string Lost =
        "Your games are still there, and so are OPL's files. But OPL's setting, which says where they are, is lost, so OPL may show no apps, artwork or saves, or older ones. "
        + "Loadout writes it again, and changes nothing else. Do this before you start OPL.";

    [Fact]
    public async Task ThePartitionsWithOplsFilesAreOfferedTheLikeliestFirst()
    {
        using var bay = LostDisk();

        var plan = await PlanAsync(bay, last: "+OLD");

        Assert.Equal(["+OLD", "+OPL"], plan.Partitions);

        // Asked of each "+" partition, somebody's +MEDIA too, and of no other.
        Assert.Equal(3, bay.Commands.Count(command => command == BayWire.CommandOplSwitch));
        var question = plan.Question!;
        Assert.Equal(("Which partition has OPL's files?", "_Use this partition", CardQuestionKind.Warn, true), (question.Title, question.Confirm, question.Kind, question.CancelIsDefault));
        Assert.Equal(["+OLD, 512 MB (most likely)", "+OPL, 128 MB"], question.Picker!.Options);
        Assert.Equal(0, question.Picker.Selected);
        Assert.Equal(
            Lost, question.Body);
        Assert.Equal(("The hard disk may be failing. When this is done, back up your saves on Memory cards.", true), (question.Note, question.NoteWarns));
        Assert.Empty(question.Items);
        Assert.Equal("+OPL", plan.PartitionOf(new FileAnswer(1, 0, string.Empty)));
        Assert.False(bay.OplJobRuns);
    }

    [Fact]
    public async Task WithOnePartitionThereIsNothingToPick()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();

        var plan = await PlanAsync(bay);

        Assert.Equal(["+OPL"], plan.Partitions);
        Assert.Equal(("Switch OPL to +OPL again?", "_Use +OPL", null), (plan.Question!.Title, plan.Question.Confirm, plan.Question.Picker));
        Assert.Equal(Lost, plan.Question.Body);
        Assert.Equal("+OPL", plan.PartitionOf(new FileAnswer(0, 0, string.Empty)));
    }

    // Somebody's +MEDIA isn't told; a copy that isn't whole is, with the reason.
    [Fact]
    public async Task ACopyThatIsntWholeIsToldButNotOffered()
    {
        using var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        bay.CutOplJobAfter(40);
        bay.StepOplJob(100_000);
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();

        var plan = await PlanAsync(bay);

        Assert.Equal(["+OPL"], plan.Partitions);
        Assert.Equal(["Not offered: +OPL2. Loadout didn't finish copying OPL's files to this partition, so choose the one OPL used before."], plan.Question!.Items);
    }

    // Without the record only the partition itself can tell: its second mark says that the copy was whole.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithTheRecordGoneACopyIsOfferedOnlyWithTheMarkOfAWholeOne(bool whole)
    {
        using var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        for (var step = 0; step < 1000 && !(whole ? bay.PathFiles.ContainsKey("hdd0:+OPL2/" + FakeLoadoutBay.OplWholeMark) : step >= 40); step++)
        {
            bay.StepOplJob(1);
        }

        bay.StepOplJob(1);
        bay.PowerOff();
        Assert.Equal((whole, "+OPL"), (bay.PathFiles.ContainsKey("hdd0:+OPL2/" + FakeLoadoutBay.OplWholeMark), bay.OplPartitionName));
        bay.PathFiles.Remove(FakeLoadoutBay.OplRecordPath);
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();

        var plan = await PlanAsync(bay);

        Assert.Equal(whole ? ["+OPL", "+OPL2"] : ["+OPL"], plan.Partitions);
        Assert.Equal(whole ? 0 : 1, plan.Question!.Items.Count);
    }

    [Fact]
    public async Task WithoutOplsFilesAnywhereThereIsNothingToAsk()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();
        bay.PathFolders.RemoveWhere(path => path.StartsWith("hdd0:+OPL/", StringComparison.Ordinal));

        var plan = await PlanAsync(bay);

        Assert.Equal(
            (CardNewsKind.Warn, "No partition with OPL's files was found", "Nothing was changed."),
            (plan.Refusal!.News.Kind, plan.Refusal.News.Headline, plan.Refusal.News.Detail));
    }

    [Fact]
    public async Task ASettingThatIsThereOrCantBeReadIsLeftAsItIs()
    {
        using var bay = OplDisk.Bay();
        Assert.Equal((FilesTexts.OplSettingThere, true), ((await PlanAsync(bay)).Refusal!.News, (await PlanAsync(bay)).Refusal!.ReadAgain));

        bay.OplSettingUnreadable = true;
        Assert.Equal(FilesTexts.OplSettingHasNoPlace, (await PlanAsync(bay)).Refusal!.News.Detail);
        bay.Partitions!.Add(new("+OPL2", 1024));
        Assert.Equal(FilesTexts.OplSettingUnread, (await PlanAsync(bay)).Refusal!.News.Detail);

        using var later = OplDisk.Bay();
        later.ConsoleInfo += "opl_move=none\nopl_setting=another word\n";
        Assert.Equal(FilesTexts.OplLoadoutTooOld, (await PlanAsync(later)).Refusal!.News.Detail);
    }

    [Fact]
    public async Task WhileAChangeRunsItSaysOnlyToWait()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        var read = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync() };
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);

        Assert.Equal(FilesTexts.OplChangesNow, (await OplChoices.PlanAsync(client, new FilesContext(read, null, null), null, null, CancellationToken.None)).Refusal!.News);
    }

    [Fact]
    public async Task AnotherPs2AndAStopEndIt()
    {
        using var bay = LostDisk();
        var refused = (await PlanAsync(bay, setup: Snapshot(PlusOplInfo + "console_id=another\n"))).Refusal!;
        Assert.Equal(("Another PS2 answers at 127.0.0.1 now", true), (refused.News.Headline, refused.ReadAgain));

        using var client = await ConnectAsync(bay);
        var read = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync() };
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        Assert.Equal(FilesTexts.OplStoppedBefore, (await OplChoices.PlanAsync(client, new FilesContext(read, null, null), null, null, stopped.Token)).Refusal!.News);
    }

    [Fact]
    public void TheChoicesLineIsTheFirstThatHolds()
    {
        var disk = OplMovePlanTests.ListOf(["+OPL"]);
        var setup = Snapshot(PlusOplInfo + "opl_setting=lost\nopl_move=none\n");

        Assert.Null(OplChoices.Off(disk, setup, false, false, false));
        Assert.Equal(FilesTexts.OplWaitForJob, OplChoices.Off(null, setup, true, true, true, true));
        Assert.Equal(FilesTexts.OplWaitForInstall, OplChoices.Off(null, setup, true, false, true, true));
        Assert.Equal("First undo your changes in PS2 Setup.", OplChoices.Off(null, setup, false, false, true, true));
        Assert.Equal(
            "Loadout couldn't read the hard disk's list of games. Loadout Bay did not answer within 30 seconds. Connect again to try once more.",
            OplChoices.Off(null, setup, false, false, false, listError: "Loadout Bay did not answer within 30 seconds."));
        Assert.Equal("Loadout couldn't read the hard disk's list of games. Connect again to try once more.", OplChoices.Off(null, setup, false, false, false));
        Assert.Equal(FilesTexts.OplNoHardDisk, OplChoices.Off(null, Snapshot("romver=0160EC20020319\n"), false, false, false));
        Assert.Equal(FilesTexts.OplSharedDisk, OplChoices.Off(disk with { ApaJail = true }, setup, false, false, false, true));
        Assert.Equal(FilesTexts.RepairFirst, OplChoices.Off(null, setup, false, false, false, true));
    }

    // ---- The choice itself ----

    [Fact]
    public void TheChoiceNamesThePartitionTwiceAndSaysWhetherItIsTheUsers()
    {
        var asks = BayWire.WriteOplChoiceRequest("+OLD", confirmed: false);
        var does = BayWire.WriteOplChoiceRequest("+OLD", confirmed: true);

        Assert.Equal((104, 104, 2, 3), (asks.Length, does.Length, asks[0], does[0]));
        Assert.Equal("+OLD".PadRight(36, '\0') + "+OLD".PadRight(36, '\0'), Encoding.ASCII.GetString(does, 4, 72));
        Assert.All(does[76..], one => Assert.Equal(0, one));
        Assert.Equal(asks[1..], does[1..]);
    }

    [Fact]
    public async Task TheChoiceWritesTheSettingAndKeepsTheLostOne()
    {
        using var bay = LostDisk();
        var lost = bay.PathFiles[FakeLoadoutBay.OplSettingPath];
        using var client = await ConnectAsync(bay);

        await client.CheckOplChoiceAsync("+OLD");
        Assert.Equal(lost, bay.PathFiles[FakeLoadoutBay.OplSettingPath]);

        var after = await client.ChooseOplAsync("+OLD");

        Assert.Equal(("+OLD", OplSetting.Named), (after.OplPartition, after.OplSetting));
        Assert.Equal("hdd_partition=+OLD\r\n", Encoding.ASCII.GetString(bay.PathFiles[FakeLoadoutBay.OplSettingPath]));
        Assert.Equal(lost, bay.PathFiles[FakeLoadoutBay.OplLostPath]);
        Assert.Contains(bay.Partitions!, one => one.Name == "+OPL");
        Assert.False(bay.OplJobRuns);
        Assert.Equal(BayWire.StatusStale, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.ChooseOplAsync("+OPL"))).Status);
    }

    // The cut change is over then: its record tells the caller what is in doubt, and what became of its partition.
    [Fact]
    public async Task TheChoiceEndsAChangeThatWasCutAndTellsOfIt()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        client.Dispose();
        bay.CutOplJobAfter(40);
        bay.StepOplJob(100_000);
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();
        using var second = await ConnectAsync(bay);

        var record = (await second.ChooseOplAsync("+OPL")).OplMove!;

        Assert.Equal((OplMoveEnd.Cancelled, OplMoveDoubt.CantTell, OplNewPartition.MayBeThere, Id), (record.End, record.Doubt, record.NewOne, record.Id));
        Assert.Contains(bay.Partitions!, one => one.Name == "+OPL2");
    }

    [Fact]
    public async Task EachRefusalOfTheChoiceSaysWhatIsInTheWay()
    {
        async Task<LoadoutBayException> Refused(string name, Action<FakeLoadoutBay>? before = null, bool checks = true)
        {
            using var bay = LostDisk();
            before?.Invoke(bay);
            using var client = await ConnectAsync(bay);
            var refused = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => client.ChooseOplAsync(name));
            if (checks)
            {
                Assert.Equal(refused.Status, (await Assert.ThrowsAnyAsync<LoadoutBayException>(() => client.CheckOplChoiceAsync(name))).Status);
            }

            Assert.Equal("\u0001\u0002somebody's"u8.ToArray(), bay.PathFiles[FakeLoadoutBay.OplSettingPath]);
            return refused;
        }

        Assert.Equal(BayWire.StatusNotFound, (await Refused("+GONE")).Status);
        Assert.Equal(BayWire.StatusNotFound, (await Refused("+MEDIA")).Status);
        Assert.Equal(BayWire.StatusInvalid, (await Refused("__common")).Status);
        var held = await Refused("+OLD", bay => bay.DiskTakes = "+OLD");
        Assert.True(held.ChangeHeld);
        Assert.Equal(
            "The hard disk still has an earlier change to finish, which may take +OLD away, so OPL can't go there. The disk may be failing.", held.Message);

        // Only the yes meets these.
        var nine = await Refused(
            "+OLD", bay =>
            {
                for (var number = 1; number <= 9; number++)
                {
                    bay.PathFiles[FakeLoadoutBay.OplLostPath + (number == 1 ? string.Empty : number.ToString(System.Globalization.CultureInfo.InvariantCulture))] = [1];
                }
            },
            checks: false);
        Assert.Equal(
            (BayWire.StatusExists, "OPL's setting was lost nine times on this hard disk, so it is probably failing. Copy what you want to keep to this PC, on the Files tab."),
            (nine.Status, nine.Message));
        var full = await Refused(
            "+OLD", bay =>
            {
                for (var number = 0; number < 60; number++)
                {
                    bay.PathFiles["hdd0:__common/OPL/other-program-" + number + ".cfg"] = [1];
                }
            },
            checks: false);
        Assert.Equal(BayWire.StatusFolderFull, full.Status);
        Assert.EndsWith("Deleting files there can help, the newest first.", full.Message, StringComparison.Ordinal);
    }
}
