using Loadout.Fakes;

namespace Loadout.Bay;

public sealed class BayUpgradeTests
{
    private static readonly byte[] Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', .. new byte[(2 * BayWire.FileChunkMaxBytes) + 99]];

    public BayUpgradeTests()
    {
        BayUpgrade.FirstWait = TimeSpan.Zero;
        BayUpgrade.RetryInterval = TimeSpan.FromMilliseconds(20);
    }

    [Fact]
    public void LoadoutGreetsTheCopyItStartedBeforeThatCopyStartsTheSavedOneAgain()
    {
        // Loadout Bay's own figure: a copy started with ELF_RUN that no PC greets within it starts the file it came from.
        var header = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bay", "LoadoutBaySource", "upgrade.h"));
        var wayBack = TimeSpan.FromSeconds(int.Parse(
            System.Text.RegularExpressions.Regex.Match(header, @"#define UPGRADE_WAY_BACK_SECONDS (\d+)").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture));

        // Loadout's last try starts before its wait ends and a retry later, and its greeting goes out once it connects. The
        // new copy's time starts a second or more after Loadout's (the old copy waits a second before its reset), so this
        // is the latest its greeting comes, by the new copy's time too.
        var latestGreeting = BayUpgrade.DefaultFirstWait + BayUpgrade.DefaultRestartTimeout + BayUpgrade.DefaultRetryInterval
            + LoadoutBayClient.ConnectTimeout;

        Assert.Equal(TimeSpan.FromMinutes(3), wayBack);
        Assert.True(latestGreeting + TimeSpan.FromMinutes(1) <= wayBack, $"Loadout greets the new copy as late as {latestGreeting}, with the way back at {wayBack}.");
    }

    [Fact]
    public async Task TheNewCopyIsStartedAndSavesItselfOnceItAnswersWithTheTag()
    {
        using var bay = new FakeLoadoutBay();
        var stages = new List<BayUpgradeStage>();

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, new SynchronousProgress<BayUpgradeStage>(stages.Add), bay.Port);

        Assert.Equal([Elf], bay.StartedElfs);
        Assert.Equal(Elf, bay.SavedElf);
        Assert.Matches("^[0-9a-f]{16}$", bay.RunTag);
        Assert.Equal(new BayUpgradeResult("0.1.0", Saved: true), result);
        Assert.Equal([BayUpgradeStage.Sending, BayUpgradeStage.Starting, BayUpgradeStage.WaitingForRestart, BayUpgradeStage.Saving], stages);
    }

    [Fact]
    public async Task WithoutSavingNothingIsWritten()
    {
        using var bay = new FakeLoadoutBay();

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: false, port: bay.Port);

        Assert.Single(bay.StartedElfs);
        Assert.Null(bay.SavedElf);
        Assert.False(result.Saved);
    }

    [Fact]
    public async Task TheGreetingNamesTheTagTheCopyWasStartedWith()
    {
        using var bay = new FakeLoadoutBay { RunTag = "0123456789abcdef" };

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal("0123456789abcdef", client.Hello.RunTag);
    }

    [Fact]
    public async Task ALoadoutBayOfAnotherProtocolVersionStillTakesAndStartsTheElf()
    {
        using var bay = new FakeLoadoutBay(protocolVersion: BayWire.ProtocolVersion + 1);
        await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port));

        using (var client = await LoadoutBayClient.ConnectForUpgradeAsync("127.0.0.1", bay.Port))
        {
            Assert.Equal(BayWire.ProtocolVersion + 1, client.Hello.ProtocolVersion);
            await client.SendElfAsync(Elf);
            await client.RunElfAsync("feed");
        }

        Assert.Equal([Elf], bay.StartedElfs);
        Assert.Equal("feed", bay.RunTag);
    }

    [Fact]
    public async Task ALoadoutBayBeforeProtocol5IsToldApart()
    {
        using var bay = new FakeLoadoutBay(protocolVersion: 4);
        using var client = await LoadoutBayClient.ConnectForUpgradeAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SendElfAsync(Elf));

        Assert.Equal("This Loadout Bay is too old to take a new version over the network. In Settings, put the new one on a USB stick and start it from there once.", error.Message);
        Assert.Empty(bay.StartedElfs);
    }

    [Fact]
    public async Task AFileThatIsNotAnElfIsNotStarted()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        await client.SendElfAsync(new byte[100]);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RunElfAsync("feed"));

        Assert.Equal(BayWire.StatusNotExecutable, error.Status);
        Assert.Empty(bay.StartedElfs);
    }

    [Fact]
    public async Task ACopyNotStartedFromAUsbDriveRunsButIsNotSaved()
    {
        using var bay = new FakeLoadoutBay { StartedFromUsb = false };

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);

        Assert.False(result.Saved);
        Assert.Equal("It saves its update only over its own file, loadout-bay.elf, on the hard disk or a USB stick.", result.NotSaved);
        Assert.Equal("The PS2 starts the old one next time.", result.NextStart);
        Assert.Single(bay.StartedElfs);
        Assert.Null(bay.SavedElf);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        await client.SendElfAsync(Elf);
        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SaveElfAsync());
        Assert.Contains("only over its own file, loadout-bay.elf", error.Message, StringComparison.Ordinal);
        Assert.Equal(BayWire.StatusNotPermitted, error.Status);
    }

    [Fact]
    public async Task ASaveWithoutRoomLeavesTheNewCopyRunningAndSaysWhy()
    {
        // As on a real PS2: OPL's partition was full, the new copy ran, and the page said it "wasn't updated".
        using var bay = new FakeLoadoutBay { ElfSaveStatus = BayWire.StatusNoSpace };

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);

        Assert.False(result.Saved);
        Assert.Equal("0.1.0", result.Version);
        Assert.Single(bay.StartedElfs);
        Assert.Null(bay.SavedElf);
        Assert.StartsWith("There isn't room for the new Loadout Bay beside the old one", result.NotSaved);
        Assert.DoesNotContain("game", result.NotSaved);

        // A bigger OPL partition helps only where it is there, not on a stick, nor against another failure.
        Assert.False(result.NoRoom);
        bay.ConsoleInfo += "bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n";
        result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);
        Assert.Equal((true, null), (result.NoRoom, result.FullOld));

        // Nor where the PS2 started it from a partition OPL has left, which stays as full as it is.
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("bay=hdd0:+OPL/", "bay=hdd0:+OPL0/", StringComparison.Ordinal);
        result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);
        Assert.Equal((false, "+OPL0"), (result.NoRoom, result.FullOld));
        bay.ElfSaveStatus = BayWire.StatusIo;
        result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);
        Assert.Equal((false, null), (result.NoRoom, result.FullOld));
    }

    [Fact]
    public async Task ASaveOnAStickSwappedSinceIsntMadeAndSaysWhy()
    {
        // Loadout Bay 0.12.0-dev.265 looks at the stick's mark before it saves itself there.
        using var bay = new FakeLoadoutBay { ElfSaveStatus = BayWire.StatusStale };

        // The stick in the PS2 has a Loadout Bay of its own there: which one the PS2 starts next time can't be told.
        bay.ConsoleInfo += "bay=mass0:/loadout-bay.elf\n";
        bay.PathFiles["mass0:/loadout-bay.elf"] = [1, 2, 3];

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);

        Assert.False(result.Saved);
        Assert.Null(bay.SavedElf);
        Assert.Equal(("The USB stick in the PS2 changed since Loadout read it, so Loadout left it as it was.", string.Empty), (result.NotSaved, result.NextStart));
    }

    // On a big USB stick with little room the save may take minutes: its driver reads the whole FAT for each free place.
    [Theory]
    [InlineData(40)]
    [InlineData(590)]
    public async Task ASaveThatTakesMinutesIsWaitedFor(int seconds)
    {
        using var bay = new FakeLoadoutBay();
        using var client = await SavingAsync(bay, TimeSpan.FromSeconds(seconds));

        await client.SaveElfAsync();

        Assert.Equal(Elf, bay.SavedElf);
    }

    [Fact]
    public async Task ASaveThatNeverAnswersEndsAfterTenMinutes()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await SavingAsync(bay, TimeSpan.FromMinutes(10));

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SaveElfAsync());

        Assert.Equal((true, "Loadout Bay did not answer within 600 seconds."), (error.TimedOut, error.Message));
    }

    // A PS2 switched off as it saves: TCP's probes close the connection within 45 s (BayOutOfStepTests), here at once.
    [Fact]
    public async Task APs2ThatGoesOffAsItSavesIsALostConnection()
    {
        using var bay = new FakeLoadoutBay { HangUpOn = (BayWire.CommandElfSave, 1) };

        var result = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal((false, "The connection to Loadout Bay was lost.", string.Empty), (result.Saved, result.NotSaved, result.NextStart));
        Assert.Null(bay.SavedElf);
    }

    // Loadout Bay with the ELF sent, whose save takes so long; its answer comes well after the client gave up, if it does.
    private static async Task<LoadoutBayClient> SavingAsync(FakeLoadoutBay bay, TimeSpan takes)
    {
        var clock = new FakeClock();
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandElfSave)
            {
                clock.Advance(takes);
                Thread.Sleep(200);
            }
        };
        var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        client.Clock = clock;
        await client.SendElfAsync(Elf);
        return client;
    }

    // Why the save failed names the device the file is on, and the old one starts next time only where its file is still there.
    [Theory]
    [InlineData("mass0:/loadout-bay.elf", BayWire.StatusIo, "The PS2's USB stick gave an error. Check that it's pushed in well, then try again.")]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", BayWire.StatusIo, "The PS2's hard disk driver reported an error.")]
    [InlineData("mass0:/loadout-bay.elf", BayWire.StatusNotFound, "The folder Loadout Bay was started from isn't on the PS2 any more.")]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", BayWire.StatusNotFound, "The folder Loadout Bay was started from isn't on the PS2 any more.")]
    [InlineData(
        "mass0:/loadout-bay.elf", BayWire.StatusBusy,
        "The USB stick lists loadout-bay.elf, or its older copy, under two names, which can happen when the PS2 goes off during a change. "
            + "Plug the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check. Then update Loadout Bay again.")]
    [InlineData(
        "hdd0:__common/loadout-bay.elf", BayWire.StatusBusy,
        "A change of OPL's partition was cut short, so the new Loadout Bay wasn't saved. Connect again, then update Loadout Bay again.")]
    [InlineData("mass0:/loadout-bay.elf", BayWire.StatusNoDevice, "Loadout Bay found no USB stick in the PS2.")]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", BayWire.StatusNoDevice, "Loadout Bay found no usable hard disk.")]
    [InlineData(
        "mass0:/loadout-bay.elf", BayWire.StatusAccessDenied,
        "loadout-bay.elf.bak, the copy it keeps of the old Loadout Bay, is marked read-only on the USB stick, so the PS2 can't replace it. Take the mark off on a PC, then try again.")]
    public async Task ASaveThatFailsNamesItsDeviceAndWhatStartsNextTime(string file, int status, string why)
    {
        using var bay = new FakeLoadoutBay { ElfSaveStatus = status };
        bay.ConsoleInfo += "bay=" + file + "\n";
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", "hdd0:+OPL/APPS/Loadout-Bay", "hdd0:__common"]);

        var gone = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);
        bay.PathFiles[file] = [1, 2, 3];
        var there = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);
        bay.StickOut = true;
        var unknown = await BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port);

        Assert.Equal(
            (why, "loadout-bay.elf isn't " + (file[0] == 'm' ? "on the USB stick" : file.Contains("__common", StringComparison.Ordinal) ? "in __common" : "in +OPL") + " any more: copy it there again, or the PS2 can't start Loadout Bay next time."),
            (gone.NotSaved, gone.NextStart));
        Assert.Equal((why, "The PS2 starts the old one next time."), (there.NotSaved, there.NextStart));
        Assert.Equal((why, file[0] == 'm' ? string.Empty : "The PS2 starts the old one next time."), (unknown.NotSaved, unknown.NextStart));
    }

    [Fact]
    public async Task AStartPathTheNewCopyCantBeGivenIsSaid()
    {
        using var bay = new FakeLoadoutBay { ElfRunStatus = BayWire.StatusNameTooLong };

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.RunAsync("127.0.0.1", Elf, save: true, port: bay.Port));

        Assert.Equal(
            "The path of the folder Loadout Bay was started from is too long for it to start a new version. Move it to a folder with a shorter path, then try again.",
            error.Message);
        Assert.Empty(bay.StartedElfs);
    }

    [Fact]
    public async Task TooLittleRoomInOplsPartitionIsToldBeforeAnythingIsSent()
    {
        using var bay = new FakeLoadoutBay { OplFreeBytes = 0 };
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];

        var room = await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port);

        Assert.Equal(new BayUpgradeRoom(0, Elf.Length + BayUpgrade.SaveOverheadBytes), room);
        Assert.Empty(bay.StartedElfs);
    }

    [Fact]
    public async Task TheOldBackupCountsAsRoomAsTheNewCopyDeletesItWhenShort()
    {
        // As on a real PS2, where OPL's partition held 3.8 MiB beside the old Loadout Bay's 3.4 MB backup.
        using var bay = new FakeLoadoutBay { OplFreeBytes = 1000 };
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];
        bay.Files[(BayFolder.App, "loadout-bay.elf.bak")] = new byte[Elf.Length + (int)BayUpgrade.SaveOverheadBytes - 1000];

        Assert.Null(await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port));

        bay.Files[(BayFolder.App, "loadout-bay.elf.bak")] = new byte[Elf.Length / 2];
        var room = await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port);

        Assert.Equal(new BayUpgradeRoom(1000, Elf.Length + BayUpgrade.SaveOverheadBytes - (Elf.Length / 2)), room);
    }

    [Theory]
    [InlineData(true, 1L << 20)]
    [InlineData(false, 0L)]
    public async Task RoomIsOnlyLackingWhenTheCopyOnTheHardDiskCantBeSavedBesideItself(bool onHardDisk, long freeBytes)
    {
        // Enough room, or no copy in OPL's APPS folder, so the running one came from a USB drive this can't measure.
        using var bay = new FakeLoadoutBay { OplFreeBytes = freeBytes };
        if (onHardDisk)
        {
            bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];
        }

        Assert.Null(await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port));
    }

    // The room is measured where the running Loadout Bay saves itself, whatever copy OPL's
    // APPS folder holds.
    [Theory]
    [InlineData("mass0:/loadout-bay.elf", false)]
    [InlineData("mc0:/APPS/loadout-bay.elf", false)]
    [InlineData("hdd0:__common/Loadout/loadout-bay.elf", false)]
    [InlineData("hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", true)]
    [InlineData("hdd0:+OPL/Tools/loadout-bay.elf", true)]
    public async Task RoomIsMeasuredWhereTheRunningLoadoutBayStartedFrom(string running, bool measured)
    {
        using var bay = new FakeLoadoutBay { OplFreeBytes = 1000 };
        bay.ConsoleInfo += "bay=" + running + "\n";
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", "hdd0:+OPL/APPS/Loadout-Bay", "hdd0:+OPL/Tools", "hdd0:+OPL2", "hdd0:+OPL2/APPS", "hdd0:+OPL2/APPS/Loadout-Bay"]);
        bay.PathFiles[running] = [1, 2, 3];
        bay.PathFiles[running + ".bak"] = new byte[Elf.Length / 2];

        Assert.Equal(
            measured ? new BayUpgradeRoom(1000, Elf.Length + BayUpgrade.SaveOverheadBytes - (Elf.Length / 2)) : null,
            await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port));
    }

    // After OPL moved from +OPL to +OPL2: only a Loadout Bay in the partition OPL uses is measured by the room there.
    [Theory]
    [InlineData("+OPL2", 890, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL2", 890, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL2", 1, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL2", 1, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", true)]
    [InlineData("+OPL", 10, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL", 10, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL", 3, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("+OPL", 3, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", true)]
    [InlineData("+OPL", 3, "mass0:/loadout-bay.elf", false)]
    public async Task AfterAMoveTheRoomIsOplsOnlyForALoadoutBayThere(string opl, int freeMegabytes, string running, bool lacking)
    {
        const int Size = 4_366_580;
        using var bay = new FakeLoadoutBay { OplFreeBytes = (long)freeMegabytes << 20 };
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("opl_partition=+OPL\n", "opl_partition=" + opl + "\n", StringComparison.Ordinal) + "bay=" + running + "\n";
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", "hdd0:+OPL/APPS/Loadout-Bay", "hdd0:+OPL2", "hdd0:+OPL2/APPS", "hdd0:+OPL2/APPS/Loadout-Bay"]);
        bay.PathFiles[running] = [1, 2, 3];

        Assert.Equal(
            lacking ? new BayUpgradeRoom((long)freeMegabytes << 20, Size + BayUpgrade.SaveOverheadBytes) : null,
            await BayUpgrade.CheckRoomAsync("127.0.0.1", Size, bay.Port));
    }

    [Fact]
    public async Task ALoadoutBayOfAnotherProtocolIsNotAskedForRoom()
    {
        using var bay = new FakeLoadoutBay(protocolVersion: BayWire.ProtocolVersion - 1) { OplFreeBytes = 0 };
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];

        Assert.Null(await BayUpgrade.CheckRoomAsync("127.0.0.1", Elf.Length, bay.Port));
    }

    [Fact]
    public async Task ACopyThatNeverAnswersWithTheTagEndsInATimeout()
    {
        using var bay = new FakeLoadoutBay { NewCopyNeverStarts = true };

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.RunAsync(
            "127.0.0.1", Elf, save: true, port: bay.Port, restartTimeout: TimeSpan.FromMilliseconds(300)));

        Assert.Contains("did not answer within", error.Message);
        Assert.Contains("is not the one just sent", error.Message);
        Assert.Null(bay.SavedElf);
    }

    [Fact]
    public async Task WithoutATimeoutOfItsOwnTheUpdateWaitsLoadoutsTimeForTheCopy()
    {
        // As the app runs it: no timeout given, so Loadout's own (RestartTimeout, 90 seconds) decides, here made short.
        using var bay = new FakeLoadoutBay { NewCopyNeverStarts = true };
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        BayUpgrade.RestartTimeout = TimeSpan.FromMilliseconds(300);
        try
        {
            var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.RunAsync(
                "127.0.0.1", Elf, save: true, port: bay.Port, cancellationToken: cancel.Token));

            Assert.Contains("did not answer within", error.Message);
            Assert.EndsWith(
                "The PS2 goes back to the Loadout Bay saved on it by itself within about 3 minutes; Connect again then.", error.Message);
            Assert.Null(bay.SavedElf);
        }
        finally
        {
            BayUpgrade.RestartTimeout = BayUpgrade.DefaultRestartTimeout;
        }
    }

    [Fact]
    public async Task ALoadoutBayThatStartsAgainIsKnownByItsTag()
    {
        var tag = BayUpgrade.NewTag();
        Assert.Matches("^[0-9a-f]{16}$", tag);
        Assert.NotEqual(tag, BayUpgrade.NewTag());

        // Another answers first, then it does.
        using var bay = new FakeLoadoutBay { RunTag = BayUpgrade.NewTag() };
        var greeted = 0;
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && ++greeted == 3)
            {
                bay.RunTag = tag;
            }
        };
        using (var started = await BayUpgrade.WaitForAsync("127.0.0.1", tag, TimeSpan.FromSeconds(20), bay.Port))
        {
            Assert.Equal((tag, 3), (started.Hello.RunTag, greeted));
        }

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayUpgrade.WaitForAsync("127.0.0.1", BayUpgrade.NewTag(), TimeSpan.FromMilliseconds(100), bay.Port));
        Assert.Contains("did not answer within", error.Message);
    }

    [Fact]
    public async Task OnTheHardDiskTheElfAndItsTitleConfigGoInTheAppFolder()
    {
        using var bay = new FakeLoadoutBay();
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [1, 2, 3];

        await BayUpgrade.PutOnHardDiskAsync(bay.Listed, "127.0.0.1", Elf, port: bay.Port);

        Assert.Equal(Elf, bay.Files[(BayFolder.App, "loadout-bay.elf")]);
        Assert.Equal("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n", System.Text.Encoding.ASCII.GetString(bay.Files[(BayFolder.App, "title.cfg")]));
        Assert.Equal(2, bay.Files.Keys.Count(key => key.Folder == BayFolder.App));
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
