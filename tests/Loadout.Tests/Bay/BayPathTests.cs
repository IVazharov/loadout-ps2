using System.Buffers.Binary;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Vmc;

namespace Loadout.Bay;

public sealed class BayPathTests
{
    private const string App = "hdd0:+OPL/APPS/Test";

    private const string Elf = App + "/BOOT.ELF";

    private const string SampleInfo =
        "romver=0160EC20020319\n" +
        "hdd_boot=unknown\n" +
        "opl_partition=+OPL\n" +
        "opl_free=66756608\n" +
        "apa_jail=0\n" +
        "config_unparsed=1\n" +
        "bay=mass0:/loadout-bay.elf\n" +
        "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n" +
        "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\n" +
        "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n" +
        "launch=mc0:/APPS/WLE.ELF\n" +
        "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n" +
        "launch_by=mc0:/SYS-CONF/PS2BBL.INI|mc0:/APPS/WLE.ELF\n" +
        "launch_by=without a bar\n" +
        "marker=hdd0:__system/osd/osdmain.elf\n" +
        "a_key_from_a_newer_bay=whatever\n";

    // A Loadout Bay whose disk has OPL's partition with an empty app folder in APPS.
    private static FakeLoadoutBay BayWithApp()
    {
        var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", App]);
        return bay;
    }

    [Fact]
    public async Task AFileOfThreeChunksIsWrittenCommittedAndReadBackWhole()
    {
        using var bay = BayWithApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[(2 * BayWire.FileChunkMaxBytes) + 1234];
        new Random(11).NextBytes(content);
        var sent = new List<long>();

        await client.WritePathAsync(Elf, content, confirmed: false, new SynchronousProgress<long>(sent.Add));

        Assert.Equal(content, await client.ReadPathAsync(Elf));
        Assert.Equal(3, bay.Commands.Count(command => command == BayWire.CommandPathWrite));
        Assert.Equal(1, bay.Commands.Count(command => command == BayWire.CommandPathCommit));
        Assert.Equal([BayWire.PathFirstChunkMaxBytes, BayWire.PathFirstChunkMaxBytes + BayWire.FileChunkMaxBytes, content.Length], sent);
        Assert.False(bay.PathFiles.ContainsKey(Elf + ".part"));
        Assert.Equal([new BayPathEntry("BOOT.ELF", false, (uint)content.Length, bay.PathClock)], await client.ListPathAsync(App));
    }

    [Fact]
    public async Task AWriteToALoadoutBayWithoutThePathCommandsNeedsANewerOne()
    {
        // Such a Loadout Bay closes the connection on a request over 64 KiB + 128, as a whole chunk's would be.
        using var bay = new FakeLoadoutBay { KnowsPaths = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.WritePathAsync(Elf, new byte[2 * BayWire.FileChunkMaxBytes], confirmed: false));

        Assert.True(error.NeedsNewerBay);
        Assert.Equal(BayWire.FileChunkMaxBytes + 128, BayWire.PathFieldsBytes + 4 + BayWire.PathFirstChunkMaxBytes);
    }

    [Fact]
    public async Task WritingOverAFileKeepsTheOldOneAsItsBackup()
    {
        using var bay = BayWithApp();
        bay.PathFiles[Elf] = [1, 2, 3];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.WritePathAsync(Elf, new byte[] { 4, 5 }, confirmed: false);

        Assert.Equal([4, 5], bay.PathFiles[Elf]);
        Assert.Equal([1, 2, 3], bay.PathFiles[Elf + ".bak"]);
    }

    [Fact]
    public async Task ATransferCancelledBetweenChunksLeavesTheOldFileWholeAndNoPart()
    {
        using var bay = BayWithApp();
        bay.PathFiles[Elf] = [1, 2, 3];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        using var stop = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathAsync(
            Elf, new byte[(2 * BayWire.FileChunkMaxBytes) + 1], confirmed: false, new SynchronousProgress<long>(_ => stop.Cancel()), stop.Token));

        Assert.Equal([1, 2, 3], bay.PathFiles[Elf]);
        Assert.False(bay.PathFiles.ContainsKey(Elf + ".part"));
        Assert.Equal(1, bay.Commands.Count(command => command == BayWire.CommandPathWrite));
        Assert.DoesNotContain(BayWire.CommandPathCommit, bay.Commands);

        // The connection stays in step: the next request gets its own answer.
        Assert.Equal([1, 2, 3], await client.ReadPathAsync(Elf));
    }

    [Theory]
    [InlineData(BayWire.StatusCancelled, "Loadout asks before deleting anything that isn't part of an app.")]
    [InlineData(BayWire.StatusAccessDenied, "Loadout can't change this place yet.")]
    public async Task ACancelledWriteToAConfirmFileWhosePartTheGuardKeepsStillEndsAsCancelled(int partStatus, string partReason)
    {
        // As OPL's settings file (deleting its .part needs a yes) or a launcher's settings file in __sysconf (never).
        const string Target = "hdd0:+OPL/conf_opl.cfg";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        bay.PathFiles[Target] = [1, 2, 3];
        var asked = new System.Collections.Concurrent.ConcurrentQueue<(string Path, bool Confirmed)>();
        bay.Guard = (path, confirmed) =>
        {
            asked.Enqueue((path, confirmed));
            return path.EndsWith(".part", StringComparison.Ordinal) ? (partStatus, partReason)
                : confirmed ? (0, string.Empty)
                : (BayWire.StatusCancelled, "OPL keeps its settings in this file.");
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        using var stop = new CancellationTokenSource();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathAsync(
            Target, new byte[2 * BayWire.FileChunkMaxBytes], confirmed: true, new SynchronousProgress<long>(_ => stop.Cancel()), stop.Token));

        Assert.Equal(stop.Token, cancelled.CancellationToken);
        Assert.Equal([1, 2, 3], bay.PathFiles[Target]);
        Assert.Equal(BayWire.PathFirstChunkMaxBytes, bay.PathFiles[Target + ".part"].Length);
        Assert.DoesNotContain(BayWire.CommandPathCommit, bay.Commands);

        // The yes was for writing the file: the .part's delete is asked without it, so the Bay never keeps a .part.bak.
        Assert.Contains((Target + ".part", false), asked);
        Assert.DoesNotContain((Target + ".part", true), asked);
        Assert.Equal([1, 2, 3], await client.ReadPathAsync(Target));
    }

    [Fact]
    public async Task AConnectionLostWhileACancelledWritesPartIsDeletedStillEndsAsCancelled()
    {
        using var bay = BayWithApp();
        bay.PathFiles[Elf] = [1, 2, 3];
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        using var stop = new CancellationTokenSource();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathAsync(
            Elf, new byte[2 * BayWire.FileChunkMaxBytes], confirmed: false, new SynchronousProgress<long>(_ => stop.Cancel()), stop.Token));

        Assert.Equal(stop.Token, cancelled.CancellationToken);
        Assert.Contains(BayWire.CommandPathDelete, bay.Commands);
        Assert.Equal([1, 2, 3], bay.PathFiles[Elf]);
    }

    [Fact]
    public async Task AChangeTheGuardNeverAllowsIsRefusedWithItsReason()
    {
        using var bay = BayWithApp();
        bay.PathFolders.Add("hdd0:+OPL/APPS/Loadout-Bay");
        bay.Guard = (path, confirmed) => path.StartsWith("hdd0:+OPL/APPS/Loadout-Bay", StringComparison.Ordinal)
            ? (BayWire.StatusAccessDenied, "Loadout Bay keeps itself here.")
            : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var refused = await Assert.ThrowsAsync<BayGuardException>(
            () => client.WritePathAsync("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", new byte[10], confirmed: true));
        var renamed = await Assert.ThrowsAsync<BayGuardException>(
            () => client.RenamePathAsync(App, "hdd0:+OPL/APPS/Loadout-Bay", confirmed: true));

        Assert.Equal(BayPathClass.Never, refused.Class);
        Assert.Equal("Loadout Bay keeps itself here.", refused.Reason);
        Assert.Equal(BayWire.StatusAccessDenied, refused.Status);
        Assert.Contains("Loadout Bay keeps itself here.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(BayPathClass.Never, renamed.Class);
        Assert.StartsWith("Loadout Bay never renames " + App + " to hdd0:+OPL/APPS/Loadout-Bay.", renamed.Message, StringComparison.Ordinal);
        Assert.Empty(bay.PathFiles);
        Assert.Contains(App, bay.PathFolders);
        Assert.Equal(
            (BayPathClass.Never, "Loadout Bay keeps itself here."),
            await client.ClassifyPathAsync("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"));
        Assert.Equal((BayPathClass.Free, string.Empty), await client.ClassifyPathAsync(Elf));
    }

    [Fact]
    public async Task AConfirmChangeIsRefusedWithoutTheYesAndMadeWithIt()
    {
        using var bay = BayWithApp();
        bay.PathFiles[Elf] = [1, 2, 3];
        bay.Guard = (_, confirmed) => confirmed ? (0, string.Empty) : (BayWire.StatusCancelled, "A launcher starts this file.");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var write = await Assert.ThrowsAsync<BayGuardException>(() => client.WritePathAsync(Elf, new byte[] { 9 }, confirmed: false));
        var delete = await Assert.ThrowsAsync<BayGuardException>(() => client.DeletePathAsync(Elf, confirmed: false));

        Assert.Equal(BayPathClass.Confirm, write.Class);
        Assert.Equal("A launcher starts this file.", write.Reason);
        Assert.Equal(BayWire.StatusCancelled, write.Status);
        Assert.Equal(BayPathClass.Confirm, delete.Class);
        Assert.Equal([1, 2, 3], bay.PathFiles[Elf]);
        Assert.Equal((BayPathClass.Confirm, "A launcher starts this file."), await client.ClassifyPathAsync(Elf));

        await client.WritePathAsync(Elf, new byte[] { 9 }, confirmed: true);
        Assert.Equal([9], bay.PathFiles[Elf]);
    }

    [Fact]
    public async Task ALoadoutBayWithoutThePathCommandsNeedsANewerOne()
    {
        using var bay = new FakeLoadoutBay { KnowsPaths = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var list = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("hdd0:+OPL/APPS"));
        var info = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetConsoleInfoAsync());

        Assert.True(list.NeedsNewerBay);
        Assert.True(info.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, list.Status);
        Assert.Contains("Update Loadout Bay", list.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFolderOfMoreThanOnePageIsListedWhole()
    {
        using var bay = BayWithApp();
        for (var i = 0; i < 600; i++)
        {
            bay.PathFiles[App + "/F" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + ".BIN"] = [(byte)i];
        }

        bay.PathFolders.Add(App + "/SUB");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var entries = await client.ListPathAsync(App);

        Assert.Equal(601, entries.Count);
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandPathList));
        Assert.Equal(new BayPathEntry("F599.BIN", false, 1, bay.PathClock), entries[599]);
        Assert.Equal(new BayPathEntry("SUB", true, 0, null), entries[600]);
    }

    [Fact]
    public void TheConsolesSetupIsReadFromItsText()
    {
        var info = BayConsoleInfo.Parse(SampleInfo);

        Assert.Equal("0160EC20020319", info.RomVersion);
        Assert.Null(info.HardDiskBoot);
        Assert.Equal("+OPL", info.OplPartition);
        Assert.Equal(66756608, info.OplFreeBytes);
        Assert.False(info.ApaJail);
        Assert.True(info.ConfigUnparsed);
        Assert.Equal(
            [new BayLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF"), new BayLauncher("ps2bbl", "mc0:/SYS-CONF/PS2BBL.INI")],
            info.Launchers);
        Assert.Equal(["hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", "mc0:/APPS/WLE.ELF"], info.LaunchPaths);
        Assert.Equal(
            [
                new BayLaunchBy("hdd0:__sysconf/FMCB/FREEHDB.CNF", "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF"),
                new BayLaunchBy("mc0:/SYS-CONF/PS2BBL.INI", "mc0:/APPS/WLE.ELF"),
            ],
            info.LaunchBy);
        Assert.Equal("mass0:/loadout-bay.elf", info.BayPath);
        Assert.Equal(["hdd0:__system/osd/osdmain.elf"], info.Markers);
    }

    [Fact]
    public void TheSetupsOtherValuesAreRead()
    {
        var info = BayConsoleInfo.Parse("romver=\nhdd_boot=1\nopl_partition=\nopl_free=18446744073709551615\napa_jail=1\n");

        Assert.Equal(string.Empty, info.RomVersion);
        Assert.True(info.HardDiskBoot);
        Assert.Equal(string.Empty, info.OplPartition);
        Assert.Equal(long.MaxValue, info.OplFreeBytes);
        Assert.True(info.ApaJail);
        Assert.Empty(info.Launchers);
        Assert.Empty(info.LaunchPaths);
        Assert.Empty(info.Markers);
        Assert.False(BayConsoleInfo.Parse("hdd_boot=0\n").HardDiskBoot);

        // A Loadout Bay before 0.12.0-dev.37 doesn't say; one that does says 0 when it read every launcher's settings.
        Assert.False(info.ConfigUnparsed);
        Assert.False(BayConsoleInfo.Parse("apa_jail=0\nconfig_unparsed=0\n").ConfigUnparsed);

        // One before 0.12.0-dev.43 tells neither which settings name each file nor where it was started from, and one
        // that can't tell where it was started from says bay= with nothing.
        Assert.Empty(info.LaunchBy);
        Assert.Null(info.BayPath);
        Assert.Null(BayConsoleInfo.Parse("config_unparsed=0\nbay=\n").BayPath);

        // One before 0.12.0-dev.62 doesn't tell where new partitions must end: no limit is known.
        Assert.Null(info.Limit);
    }

    [Theory]
    [InlineData("apa_jail=0\napa_limit=268435456\napa_past_limit=0\n", 268435456UL, true, false)]
    [InlineData("apa_jail=0\napa_limit=268435456\napa_past_limit=1\n", 268435456UL, true, true)]
    [InlineData("apa_jail=1\napa_limit=41945088\napa_past_limit=0\n", 41945088UL, false, false)]
    [InlineData("apa_jail=1\napa_limit=268435456\napa_past_limit=1\n", 268435456UL, false, true)]
    public void WhereNewPartitionsMustEndIsReadWithItsCause(string text, ulong sectors, bool sony, bool past)
    {
        // PSBBN Definitive's full install fences at 128 GiB too, as PSBBN's start is Sony's, but its words are the
        // APA-Jail disk's: the PS2's part of the disk is what it reads.
        var limit = BayConsoleInfo.Parse(text).Limit;

        Assert.NotNull(limit);
        Assert.Equal((sectors, sony, past), (limit.Sectors, limit.Sony, limit.PartitionsPast));
    }

    [Fact]
    public void ADiskWithNoLimitHasNone()
    {
        Assert.Null(BayConsoleInfo.Parse("apa_jail=0\napa_limit=0\napa_past_limit=0\n").Limit);
        Assert.Null(BayConsoleInfo.Parse("apa_jail=0\napa_limit=x\n").Limit);
    }

    [Fact]
    public void WhetherTheLimitWasToldAtAllIsKept()
    {
        // A Loadout Bay before 0.12.0-dev.62 answers CONSOLE_INFO without apa_limit: no limit is known, which isn't
        // "no limit".
        Assert.False(BayConsoleInfo.Parse("apa_jail=0\nconfig_unparsed=0\n").LimitTold);
        Assert.True(BayConsoleInfo.Parse("apa_jail=0\napa_limit=0\napa_past_limit=0\n").LimitTold);
        Assert.True(BayConsoleInfo.Parse("apa_jail=0\napa_limit=268435456\napa_past_limit=0\n").LimitTold);
    }

    [Fact]
    public void TheFreeSpaceLineSaysWhichPartItCounts()
    {
        var sony = BayConsoleInfo.Parse("apa_jail=0\napa_limit=268435456\napa_past_limit=0\n").Limit!;
        var jail = BayConsoleInfo.Parse("apa_jail=1\napa_limit=41945088\napa_past_limit=0\n").Limit!;

        Assert.Equal("games go only in the first 128 GB of this disk, the part Sony's HDD Browser can read", sony.SpaceNote);
        Assert.Equal("games go only in the PS2's part of this disk", jail.SpaceNote);
    }

    [Fact]
    public void ARefusalPastTheLimitAndPartitionsAlreadyPastItAreWordedByCause()
    {
        var sony = BayConsoleInfo.Parse("apa_jail=0\napa_limit=268435456\napa_past_limit=1\n").Limit!;
        var jail = BayConsoleInfo.Parse("apa_jail=1\napa_limit=41945088\napa_past_limit=1\n").Limit!;

        Assert.Equal("There isn't room for this game in the first 128 GB of this disk, the part Sony's HDD Browser can read.", sony.TooLarge);
        Assert.Equal("There isn't room in the PS2's part of this disk for this game.", jail.TooLarge);
        Assert.Equal(BayWire.DescribeStatus(BayWire.StatusTooLarge), jail.TooLarge);
        Assert.Equal(
            "Some partitions on this disk end past its first 128 GB, the part Sony's HDD Browser can read, so it may stop when it lists them. Loadout leaves them where they are, and puts new games in the first 128 GB.",
            sony.PastNotice);
        Assert.Equal(
            "Some partitions on this disk end past the PS2's part of it. Loadout leaves them where they are, and puts new games in the PS2's part.",
            jail.PastNotice);
        Assert.Null((sony with { PartitionsPast = false }).PastNotice);
    }

    [Fact]
    public async Task TheConsolesSetupIsAskedFor()
    {
        using var bay = new FakeLoadoutBay { ConsoleInfo = SampleInfo };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var info = await client.GetConsoleInfoAsync();

        Assert.Equal("+OPL", info.OplPartition);
        Assert.Equal(2, info.Launchers.Count);
    }

    [Fact]
    public async Task APathLongerThan255BytesIsRefusedBeforeItIsSent()
    {
        using var bay = BayWithApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var longest = "hdd0:+OPL/" + string.Join('/', Enumerable.Repeat(new string('a', 64), 3)) + "/" + new string('b', 50);
        var tooLong = longest + "b";
        Assert.Equal(BayWire.PathMaxBytes, longest.Length);
        Assert.True(BayWire.IsPath(longest));

        await Assert.ThrowsAsync<ArgumentException>(() => client.WritePathAsync(tooLong, new byte[1], confirmed: false));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReadPathAsync(tooLong));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ListPathAsync(tooLong));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ClassifyPathAsync(tooLong));
        await Assert.ThrowsAsync<ArgumentException>(() => client.MakeFolderAsync(tooLong, confirmed: false));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DeletePathAsync(tooLong, confirmed: false));
        await Assert.ThrowsAsync<ArgumentException>(() => client.RenamePathAsync(App, tooLong, confirmed: false));

        Assert.Equal([BayWire.CommandHello], bay.Commands);
    }

    [Theory]
    [InlineData("")]
    [InlineData("+OPL/APPS")]
    [InlineData("hdd0:")]
    [InlineData("hdd0:/APPS")]
    [InlineData("hdd0:+OPL/../__mbr")]
    [InlineData("hdd0:+OPL/./APPS")]
    [InlineData("hdd0:+OPL/APPS\\Test")]
    [InlineData("hdd0:+OPL/APPS/a*b")]
    [InlineData("hdd0:+OPL/APPS/caf\u00e9")]
    [InlineData("hdd0:ThisPartitionNameIsLongerThan32By/x")]
    [InlineData("mc0:APPS")]
    [InlineData("mass:/x")]
    [InlineData("hdd1:+OPL")]
    [InlineData("mass0:/RESCUE.ELF.")]
    [InlineData("mass0:/RESCUE.ELF ")]
    [InlineData("mass0:/PS2BBL./CONFIG.INI")]
    [InlineData("mass0:/SAVE/1 %27THE EXCHANGE%27...")]
    [InlineData("hdd0:+OPL/SAVE/1 %27THE EXCHANGE%27...")]
    [InlineData("mc0:/SAVE/.")]
    [InlineData("mc1:/../x")]
    [InlineData("mc0:/SAVE/%2E")]
    [InlineData("mc0:/BESLES-50288C%3C")]
    [InlineData("mass0:/A%3AB")]
    [InlineData("mass0:/APPS%3A/x")]
    [InlineData("mc0:/A:B")]
    [InlineData("mc1:/SAVE/1: x")]
    [InlineData("hdd0:+OPL/A:B")]
    [InlineData("mc0:%3A/x")]
    [InlineData("mc0::/x")]
    [InlineData("mc0%3A/x")]
    [InlineData("mc0:/SAVE/A%3AB%3C")]
    [InlineData("hdd0:+OPL./APPS")]
    [InlineData("hdd0:+OPL/APPS/x.")]
    [InlineData("mc0:/A#B")]
    [InlineData("mc0:/A%4")]
    [InlineData("mc0:/A%4/B")]
    [InlineData("mc0:/100%")]
    [InlineData("mc0:/%G1")]
    [InlineData("mc0:/A%00B")]
    [InlineData("mc0:/A%2FB")]
    [InlineData("mc0:/%2E%2E/x")]
    [InlineData("mc0:/.%2E")]
    [InlineData("mc0:/SAVE/...")]
    [InlineData("mc1:/SAVE/%2E%2E%2E/x")]
    [InlineData("mc0:/SAVE/. ")]
    [InlineData("mc0:/SAVE/.. /BAEXEC-SYSTEM/osdmain.elf")]
    [InlineData("mc1:/ /x")]
    [InlineData("mc0:/%2E%20")]
    [InlineData("mc1:/SAVE/%20%20")]
    [InlineData("mc1:/BESLES-50000X%20/.../ ")]
    [InlineData("mass0:/RESCUE.ELF%2E")]
    [InlineData("mass0:/RESCUE.ELF%20")]
    [InlineData("mc0:/A%3FB")]
    [InlineData("mc1:/SAVE/A%2AB")]
    [InlineData("mass0:/A%5CB")]
    [InlineData("mass0:/A%09B")]
    [InlineData("hdd0:__system%2C/osd/osdmain.elf")]
    [InlineData("hdd0:%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41%41/x")]
    public void APathOutsideTheRulesIsRefused(string path)
    {
        Assert.False(BayWire.IsPath(path));
        Assert.Throws<ArgumentException>(() => BayWire.WritePathRequest(path, confirmed: false, 0));
    }

    [Theory]
    [InlineData("hdd0:+OPL")]
    [InlineData("HDD0:+OPL/APPS//Test/")]
    [InlineData("hdd0:PP.SLUS-20818.HDL.Bionicle/x")]
    [InlineData("hdd0:+OPL/APPS/My App (2)/BOOT.ELF")]
    [InlineData("mc0:/BOOT/BOOT.ELF")]
    [InlineData("mc1:/")]
    [InlineData("Mass0:/APPS")]
    [InlineData("mass0:/.hidden/a b.txt")]
    [InlineData("mc0:/ x/y.z")]
    [InlineData("mc0:/BASLUS-21005KINGDOM%232")]
    [InlineData("mass0:/APPS/Pok%c3%a9mon/BOOT.ELF")]
    [InlineData("hdd0:+OPL/APPS/%5B1%5D/100%25")]
    [InlineData("hdd0:+OPL/A%3FB%01")]
    [InlineData("hdd0:+OPL/a%2Cb")]
    [InlineData("hdd0:%2BOPL/x")]
    [InlineData("mc0:/BISLPM-65000%82%A0%7F")]
    [InlineData("mc0:/BASLUS-20062GTA30000/1 %27THE EXCHANGE%27...")]
    [InlineData("MC1:/BASLUS-20062GTA30000/4 %27GRAND THEFT AERO%27%2E%2E%2E")]
    [InlineData("mc0:/SYS-CONF /FREEMCB.CNF")]
    [InlineData("mc1:/BOOT/BOOT.ELF..")]
    [InlineData("mc1:/BESLES-50000X%20/.x./ x")]
    [InlineData("mc0:/. x/%2E%20x")]
    [InlineData("mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit")]
    [InlineData("mc0:/SAVE/a%3A.")]
    [InlineData("MC1:/SAVE%3A/A%3AB%3a")]
    [InlineData("mc0:/%3A")]
    [InlineData("hdd0:+OPL/A%3AB")]
    [InlineData("mass0:/APPS/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void APathInTheRulesIsTaken(string path)
    {
        Assert.True(BayWire.IsPath(path));
        var request = BayWire.WritePathRequest(path, confirmed: true, 4);
        Assert.Equal(BayWire.PathFieldsBytes + 4, request.Length);
        Assert.Equal(BayWire.PathFlagConfirmed, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(request));
    }

    [Theory]
    [InlineData("hdd0:+OPL/APPS/x.elf", BayWire.StatusNoDevice, "Loadout Bay found no usable hard disk.")]
    [InlineData("mc0:/SAVE/x.bin", BayWire.StatusNoDevice, "Loadout Bay found no formatted PS2 memory card in slot 1.")]
    [InlineData("MC1:/SAVE/x.bin", BayWire.StatusNoDevice, "Loadout Bay found no formatted PS2 memory card in slot 2.")]
    [InlineData("mass0:/APPS/x.elf", BayWire.StatusNoDevice, "Loadout Bay found no USB stick in the PS2.")]
    [InlineData("hdd0:+OPL/APPS/x.elf", BayWire.StatusNoSpace, "There isn't room for hdd0:+OPL/APPS/x.elf in its partition on the PS2.")]
    [InlineData("mc1:/SAVE/x.bin", BayWire.StatusNoSpace, "There isn't room for mc1:/SAVE/x.bin on the memory card.")]
    [InlineData("mass0:/APPS/x.elf", BayWire.StatusNoSpace, "There isn't room for mass0:/APPS/x.elf on the USB stick.")]
    [InlineData(
        "mc0:/SAVE/x.bin",
        BayWire.StatusNameTooLong,
        "A name in mc0:/SAVE/x.bin is too long for a memory card: a name there has at most 31 letters, and a file Loadout Bay writes at most 26.")]
    [InlineData(
        "hdd0:+OPL/APPS/x.elf",
        BayWire.StatusNameTooLong,
        "A name in hdd0:+OPL/APPS/x.elf is too long for the PS2: a file Loadout Bay writes has at most 59 letters in its name.")]
    public async Task AFailureOnAMemoryCardOrTheUsbStickNamesItsDevice(string path, int status, string message)
    {
        using var bay = new FakeLoadoutBay { Guard = (_, _) => (status, string.Empty) };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(path, new byte[1], confirmed: false));

        Assert.Equal(message, failure.Message);
        Assert.Equal(status, failure.Status);
    }

    [Fact]
    public async Task AFolderOnAMemoryCardIsNotRenamed()
    {
        using var bay = new FakeLoadoutBay { Guard = (_, _) => (BayWire.StatusNotSupported, string.Empty) };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RenamePathAsync("mc1:/SAVE", "mc1:/SAVE2", confirmed: true));

        Assert.Equal("Loadout Bay renames only files on a memory card, and mc1:/SAVE is a folder.", failure.Message);
    }

    [Fact]
    public async Task AFolderIsMadeAFileInItRenamedAndTheFolderDeletedWhole()
    {
        using var bay = BayWithApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.MakeFolderAsync("hdd0:+OPL/APPS/New", confirmed: false);
        await client.MakeFolderAsync("hdd0:+OPL/APPS/New", confirmed: false);
        await client.WritePathAsync("hdd0:+OPL/APPS/New/a.elf", new byte[] { 1 }, confirmed: false);
        await client.RenamePathAsync("hdd0:+OPL/APPS/New/a.elf", "hdd0:+OPL/APPS/New/BOOT.ELF", confirmed: false);
        var elsewhere = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.RenamePathAsync("hdd0:+OPL/APPS/New/BOOT.ELF", Elf, confirmed: false));
        var missing = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ReadPathAsync("hdd0:+OPL/APPS/New/a.elf"));
        Assert.Equal([new BayPathEntry("BOOT.ELF", false, 1, bay.PathClock)], await client.ListPathAsync("hdd0:+OPL/APPS/New"));

        await client.DeletePathAsync("hdd0:+OPL/APPS/New", confirmed: false);

        Assert.Equal(BayWire.StatusOtherFolder, elsewhere.Status);
        Assert.Equal(BayWire.StatusNotFound, missing.Status);
        Assert.Contains("hdd0:+OPL/APPS/New/a.elf", missing.Message, StringComparison.Ordinal);
        Assert.Empty(bay.PathFiles);
        Assert.DoesNotContain("hdd0:+OPL/APPS/New", bay.PathFolders);
    }

    [Fact]
    public async Task AFileIsNotWrittenEmpty()
    {
        using var bay = BayWithApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await Assert.ThrowsAsync<ArgumentException>(() => client.WritePathAsync(Elf, ReadOnlyMemory<byte>.Empty, confirmed: false));
    }

    [Fact]
    public void EscapeNameKeepsTheRulesAndEscapesTheRest()
    {
        Assert.Equal("BASLUS-21005KH2S00", BayWire.EscapeName("BASLUS-21005KH2S00"));
        Assert.Equal("My App (2)_x+y.ELF", BayWire.EscapeName("My App (2)_x+y.ELF"));
        Assert.Equal("A%23B%25", BayWire.EscapeName("A#B%"));
        Assert.Equal("%82%A0", BayWire.EscapeName("\u0082\u00A0"));
        Assert.Equal("1 %27THE EXCHANGE%27...", BayWire.EscapeName("1 'THE EXCHANGE'..."));
        Assert.Equal("1%3A The Sicilian Gambit", BayWire.EscapeName("1: The Sicilian Gambit"));
        Assert.Equal("1: The Sicilian Gambit", BayWire.UnescapeName("1%3A The Sicilian Gambit"));
        Assert.Equal("%00%2F%7F", BayWire.EscapeName("\0/\u007F"));
        Assert.Throws<ArgumentException>(() => BayWire.EscapeName("\u0100"));
    }

    [Fact]
    public void UnescapeNameRoundTripsEveryByte()
    {
        var every = new string([.. Enumerable.Range(1, 255).Select(value => (char)value)]);

        Assert.Equal(every, BayWire.UnescapeName(BayWire.EscapeName(every)));
        for (var value = 1; value <= 255; value++)
        {
            var name = ((char)value).ToString();
            Assert.Equal(name, BayWire.UnescapeName(BayWire.EscapeName(name)));
        }

        Assert.Equal("A#\u00E9", BayWire.UnescapeName("%41%23%e9"));
    }

    [Theory]
    [InlineData("%")]
    [InlineData("A%4")]
    [InlineData("%G1")]
    [InlineData("%4G")]
    [InlineData("caf\u0113")]
    public void UnescapeNameRefusesABadEscape(string segment)
    {
        Assert.Throws<FormatException>(() => BayWire.UnescapeName(segment));
    }

    [Fact]
    public void NameTextReadsUtf8ElseLatin1()
    {
        Assert.Equal("Caf\u00E9", BayWire.NameText("Caf\u00C3\u00A9"));
        Assert.Equal("\u0082", BayWire.NameText("\u0082"));
        Assert.Equal("Caf\u00E9", BayWire.NameText("Caf\u00E9"));
        Assert.Equal("BOOT.ELF", BayWire.NameText("BOOT.ELF"));
    }

    [Fact]
    public async Task ListPathAllNamesSendsTheFlagAndKeepsTheWireForm()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFiles["mc0:/A%23B"] = [1, 2, 3];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var all = await client.ListPathAsync("mc0:/", allNames: true);
        var plain = await client.ListPathAsync("mc0:/");

        var entry = Assert.Single(all);
        Assert.Equal("A#B", entry.Name);
        Assert.Equal("A%23B", entry.Wire);
        Assert.True(entry.OddName);
        Assert.False(entry.IsFolder);
        Assert.Equal(3u, entry.Size);
        Assert.Equal(0, entry.Mode);
        Assert.Empty(plain);
    }

    [Fact]
    public async Task ListPathAllNamesGivesEachNameItsBytes()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mc0:/BISLPM-65000%82%A0");
        bay.PathFolders.Add("mc0:/BASLUS-21005KH2S00");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var all = await client.ListPathAsync("mc0:/", allNames: true);

        Assert.Equal(
            [
                new BayPathEntry("BASLUS-21005KH2S00", true, 0, null),
                new BayPathEntry("BISLPM-65000\u0082\u00A0", true, 0, null) { Wire = "BISLPM-65000%82%A0", OddName = true },
            ],
            all);
        Assert.Equal(["BASLUS-21005KH2S00"], (await client.ListPathAsync("mc0:/")).Select(entry => entry.Wire));
    }

    [Fact]
    public async Task DeletePathTakesAnEscapedPath()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFiles["mc0:/A%23B"] = [1];
        bay.PathFiles["mc0:/KEEP"] = [2];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.DeletePathAsync("mc0:/A%23B", confirmed: true);

        Assert.Equal(["mc0:/A%23B"], bay.PathDeletes);
        Assert.False(bay.PathFiles.ContainsKey("mc0:/A%23B"));
        Assert.True(bay.PathFiles.ContainsKey("mc0:/KEEP"));
    }

    [Fact]
    public async Task AnEscapedNameIsReadAndWrittenInButMadeOnlyAsACardsFolder()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc0:/A%23B", "mass0:"]);
        bay.PathFiles["mc0:/A%23B/C%25D"] = [7, 8];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal([7, 8], await client.ReadPathAsync("mc0:/A%23B/C%25D"));
        await client.WritePathAsync("mc0:/A%23B/new.bin", new byte[] { 9 }, confirmed: true);
        // A memory card's folder may take an odd name (since 0.12.0-dev.137), as real saves have them; the stick's may not.
        await client.MakeFolderAsync("mc0:/A%23C", confirmed: true);
        var made = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakeFolderAsync("mass0:/A%23C", confirmed: true));
        var renamed = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.RenamePathAsync("mc0:/A%23B/new.bin", "mc0:/A%23B/n%41.bin", confirmed: true));

        Assert.Equal([9], bay.PathFiles["mc0:/A%23B/new.bin"]);
        Assert.Contains("mc0:/A%23C", bay.PathFolders);
        Assert.Equal(BayWire.StatusInvalid, made.Status);
        Assert.Equal(BayWire.StatusInvalid, renamed.Status);
        Assert.DoesNotContain("mass0:/A%23C", bay.PathFolders);
    }

    [Fact]
    public async Task ANameWithAColonIsReadMadeAndWrittenOnACardButNeverSentForTheStick()
    {
        // Tester H's H2: a game's file with a ':' in its name, which a memory card's driver keeps (since 0.12.0-dev.231).
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["mc0:", "mc1:", "mc0:/BESLES-54135GTA30001", "mass0:"]);
        bay.PathFiles["mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit"] = [7, 8];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal([7, 8], await client.ReadPathAsync("mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit"));
        await client.MakeFolderAsync("mc1:/SAVE%3A", confirmed: true);
        await client.WriteNewCardFileAsync("mc1:/SAVE%3A/A%3AB", new byte[] { 9 }, confirmed: true, null, CancellationToken.None);
        await client.DeletePathAsync("mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit", confirmed: true);
        var commands = bay.Commands.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => client.MakeFolderAsync("mass0:/A%3AB", confirmed: true));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReadPathAsync("mass0:/APPS/A%3AB"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReadPathAsync("mc0:/A:B"));

        Assert.Contains("mc1:/SAVE%3A", bay.PathFolders);
        Assert.Equal([9], bay.PathFiles["mc1:/SAVE%3A/A%3AB"]);
        Assert.False(bay.PathFiles.ContainsKey("mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit"));
        Assert.Equal(commands, bay.Commands.Count);
    }

    // An app folder holding three files and two folders, which the fake counts two places a reply: three replies.
    private static FakeLoadoutBay BayWithFiveThingsInTheApp()
    {
        var bay = BayWithApp();
        bay.PathFiles[Elf] = new byte[100];
        bay.PathFiles[App + "/title.cfg"] = new byte[20];
        bay.PathFolders.Add(App + "/lang");
        bay.PathFiles[App + "/lang/en.lng"] = new byte[3];
        bay.PathFolders.Add(App + "/lang/more");
        return bay;
    }

    [Fact]
    public async Task CountTreeAsyncAddsUpEveryReply()
    {
        using var bay = BayWithFiveThingsInTheApp();
        bay.Guard = (path, _) => path == App ? (BayWire.StatusCancelled, "A launcher starts a file inside this folder.") : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var seen = new List<BayTreeCount>();

        var count = await client.CountTreeAsync(App, new SynchronousProgress<BayTreeCount>(seen.Add));

        Assert.Equal([2L, 4L, 5L], seen.Select(reply => reply.Files + reply.Folders));
        Assert.Equal([false, false, true], seen.Select(reply => reply.Done));
        Assert.Equal(new BayTreeCount(3, 2, 123, 0, 0, null, BayPathClass.Confirm, "A launcher starts a file inside this folder.", true), count);
        Assert.Equal(seen[^1], count);
        Assert.Equal(3, bay.Commands.Count(command => command == BayWire.CommandPathTree));
    }

    [Fact]
    public async Task CountTreeAsyncStopsWhenCancelled()
    {
        using var bay = BayWithFiveThingsInTheApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        using var stop = new CancellationTokenSource();
        var seen = new List<BayTreeCount>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CountTreeAsync(
            App, new SynchronousProgress<BayTreeCount>(reply =>
            {
                seen.Add(reply);
                stop.Cancel();
            }), stop.Token));

        Assert.Single(seen);
        Assert.False(seen[0].Done);
        Assert.Equal(1, bay.Commands.Count(command => command == BayWire.CommandPathTree));
        // The connection is still in step.
        Assert.Equal(3, (await client.ListPathAsync(App)).Count);
    }

    [Fact]
    public async Task CountTreeAsyncOnAnOlderBaySaysItNeedsANewerOne()
    {
        using var bay = new FakeLoadoutBay { KnowsPaths = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.CountTreeAsync(App, null));

        Assert.True(error.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, error.Status);
    }

    [Fact]
    public void ReadPathTreeReadsEveryField()
    {
        var payload = new byte[BayWire.PathTreeReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, 5);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), 3);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(16), (9UL << 30) + 3030);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), 2);
        "The PS2 would start from this file on a USB stick, so Loadout doesn't make it."u8.CopyTo(payload.AsSpan(40));
        "mass0:/APPS/Pok%C3%A9mon/film.iso"u8.CopyTo(payload.AsSpan(40 + BayWire.PathReasonBytes));

        Assert.Equal(424, BayWire.PathTreeReplyBytes);
        Assert.Equal(
            new BayTreeCount(
                5, 3, (9L << 30) + 3030, 2, 2, "mass0:/APPS/Pok%C3%A9mon/film.iso", BayPathClass.Never,
                "The PS2 would start from this file on a USB stick, so Loadout doesn't make it.", true),
            BayWire.ReadPathTree(payload));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathTree(payload.AsSpan(1)));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), 3);
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathTree(payload));
    }

    [Fact]
    public async Task ReadPathRangeAsyncAsksAtMost64KiBAtATimeAndStopsAtTheFilesEnd()
    {
        using var bay = BayWithApp();
        var content = new byte[160_000];
        new Random(5).NextBytes(content);
        bay.PathFiles[Elf] = content;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var middle = await client.ReadPathRangeAsync(Elf, 1_000, 80_000);
        var end = await client.ReadPathRangeAsync(Elf, 120_000, 100_000);
        var past = await client.ReadPathRangeAsync(Elf, 165_000, 10);

        Assert.Equal(content[1_000..81_000], middle);
        Assert.Equal(content[120_000..], end);
        Assert.Empty(past);
        Assert.Equal(
            [(Elf, 1_000u, 65_536u), (Elf, 66_536u, 14_464u), (Elf, 120_000u, 65_536u), (Elf, 165_000u, 10u)],
            bay.PathReads);
        Assert.Empty(await client.ReadPathRangeAsync(Elf, 0, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ReadPathRangeAsync(Elf, uint.MaxValue, 2));
    }

    [Fact]
    public async Task ReadPathAsyncTellsHowMuchItHasRead()
    {
        using var bay = BayWithApp();
        var content = new byte[150_000];
        new Random(6).NextBytes(content);
        bay.PathFiles[Elf] = content;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var read = new List<long>();

        Assert.Equal(content, await client.ReadPathAsync(Elf, new SynchronousProgress<long>(read.Add)));

        Assert.Equal([65_536L, 131_072L, 150_000L], read);
        Assert.All(bay.PathReads, request => Assert.Equal((uint)BayWire.FileReadChunkBytes, request.Length));
    }

    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AFakeCardListsItsEntriesInTheCardsOrderWithTheirModes()
    {
        using var bay = new FakeLoadoutBay();
        var card = new FakeCard()
            .WithFolder("SAVE", Saved)
            .WithFile("SAVE/icon.sys", new byte[964], Saved)
            .WithFile("SAVE/data.bin", [1, 2, 3], Saved, mode: 0x2417)
            .WithFolder("A#B", Saved);
        bay.Cards[0] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var all = await client.ListPathAsync("mc0:/", allNames: true);
        var plain = await client.ListPathAsync("mc0:/");
        var save = await client.ListPathAsync("mc0:/SAVE");
        card.GivesModes = false;
        var noModes = await client.ListPathAsync("mc0:/SAVE");

        Assert.Equal(
            [
                new BayPathEntry("SAVE", true, 0, Saved) { Mode = FakeCard.FolderMode },
                new BayPathEntry("A#B", true, 0, Saved) { Wire = "A%23B", OddName = true, Mode = FakeCard.FolderMode },
            ],
            all);
        Assert.Equal(["SAVE"], plain.Select(entry => entry.Name));
        Assert.Equal(
            [new BayPathEntry("icon.sys", false, 964, Saved) { Mode = FakeCard.FileMode }, new BayPathEntry("data.bin", false, 3, Saved) { Mode = 0x2417 }],
            save);
        Assert.All(noModes, entry => Assert.Equal(0, entry.Mode));
        Assert.Equal([1, 2, 3], await client.ReadPathAsync("mc0:/SAVE/data.bin"));
        Assert.Equal(BayWire.StatusNoDevice, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("mc1:/"))).Status);
    }

    [Fact]
    public async Task CardInfoTellsTheFakeCardsWithTheRoomTheCardsDriverCounts()
    {
        using var bay = new FakeLoadoutBay();
        var save = CardFixtureBuilder.Save("BASLUS-99901LOADOUT1", "Loadout test 1", ("icon.sys", 964), ("data.bin", 5_000));
        var card = new FakeCard().WithSave(save);
        bay.Cards[0] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var slots = await client.GetCardInfoAsync();

        var image = McChange.Apply(VmcImage.Create(8, Saved), [new WriteSave(save)]).Image;
        Assert.Equal(McImage.Open(image).FreeKb, card.FreeKb);
        Assert.Equal(McImage.Open(VmcImage.Create(8, Saved)).FreeKb, new FakeCard().FreeKb);
        Assert.Equal([new BayCardSlot(BayCardKind.Ps2, card.FreeKb, 0, false), new BayCardSlot(BayCardKind.None, 0, 0, false)], slots);
    }

    [Fact]
    public void AFakeCardIsNeverSetWherePathFilesServeTheSameCard()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mc0:");

        Assert.Throws<InvalidOperationException>(() => bay.Cards[0] = new FakeCard());
        bay.Cards[1] = new FakeCard();
        Assert.NotNull(bay.Cards[1]);
    }

    [Fact]
    public void AFakeCardHoldsWhatACardImageHolds()
    {
        var card = FakeCard.From(CardFixtureBuilder.Saves);

        var contents = card.Contents();

        Assert.Equal(CardFixtureBuilder.TheSaves.Select(save => save.ContentHash), contents.Folders.Select(save => save.ContentHash));
        Assert.Equal(CardFixtureBuilder.TheSaves.Select(save => (save.Folder, save.Modified)), contents.Folders.Select(save => (save.Folder, save.Modified)));
        Assert.Equal(McImage.Open(CardFixtureBuilder.Saves).FreeKb, card.FreeKb);
    }

    [Fact]
    public async Task ANewCardFileIsWrittenAndItsTimesSetButAModeOnlyWhereThePlaceIsTheCardsQuestion()
    {
        using var bay = new FakeLoadoutBay();
        const string Starts = "A launcher starts this file.";
        var card = new FakeCard { Places = path => path == "BOOT/BOOT.ELF" ? (BayPathClass.Confirm, Starts) : (BayPathClass.Free, string.Empty) }
            .WithFolder("SAVE", Saved)
            .WithFolder("BOOT", Saved)
            .WithFile("BOOT/BOOT.ELF", [1], Saved);
        bay.Cards[1] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var later = Saved.AddDays(1);

        var asked = await Assert.ThrowsAsync<BayGuardException>(() => client.WriteNewCardFileAsync("mc1:/SAVE/data.bin", new byte[] { 1, 2, 3 }, confirmed: false, null));
        await client.WriteNewCardFileAsync("mc1:/SAVE/data.bin", new byte[] { 1, 2, 3 }, confirmed: true, null);
        await client.SetPathInfoAsync("mc1:/SAVE/data.bin", later, later, 0x2007, confirmed: true);
        var launcherFile = await Assert.ThrowsAsync<BayGuardException>(() => client.SetPathInfoAsync("mc1:/BOOT/BOOT.ELF", null, null, 0x7, confirmed: true));
        var holdingOne = await Assert.ThrowsAsync<BayGuardException>(() => client.SetPathInfoAsync("mc1:/BOOT", null, null, 0x7, confirmed: true));
        await client.SetPathInfoAsync("mc1:/BOOT", later, later, 0, confirmed: true);
        var launchersPlace = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync("mc1:/BOOT/BOOT.ELF", new byte[] { 9 }, confirmed: true, null));

        Assert.Equal(BayPathClass.Confirm, asked.Class);
        Assert.Equal(FakeCard.CardQuestion, asked.Reason);
        Assert.Equal([1, 2, 3], card.File("SAVE/data.bin"));
        Assert.Equal(["mc1:/SAVE/data.bin"], bay.NewCardFiles);
        Assert.Equal<(ushort, DateTime, DateTime)?>((0xA417, later, later), card.Info("SAVE/data.bin"));
        Assert.Equal((BayPathClass.Never, Starts), (launcherFile.Class, launcherFile.Reason));
        Assert.Equal((BayPathClass.Never, Starts), (holdingOne.Class, holdingOne.Reason));
        Assert.Equal<(ushort, DateTime, DateTime)?>((FakeCard.FolderMode, later, later), card.Info("BOOT"));
        Assert.Equal(BayWire.StatusInvalid, launchersPlace.Status);
        Assert.Equal([1], card.File("BOOT/BOOT.ELF"));
    }

    [Fact]
    public async Task ACutWriteOfANewCardFileLeavesNothingAndACommittedOneStays()
    {
        using var bay = new FakeLoadoutBay { HangUpOn = (BayWire.CommandPathCommit, 1) };
        var card = new FakeCard().WithFolder("SAVE", Saved);
        bay.Cards[0] = card;
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync("mc0:/SAVE/a.bin", new byte[] { 1 }, confirmed: true, null));
        }

        bay.HangUpAfterDoing = true;
        bay.HangUpOn = (BayWire.CommandPathCommit, 2);
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync("mc0:/SAVE/b.bin", new byte[] { 2 }, confirmed: true, null));
        }

        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.Equal(["b.bin"], (await client.ListPathAsync("mc0:/SAVE")).Select(entry => entry.Name));
        }

        Assert.Equal(["b.bin"], card.Names("SAVE"));
    }

    [Fact]
    public async Task ASwappedCardRefusesEveryChangeUntilTheConnectionEnds()
    {
        using var bay = new FakeLoadoutBay();
        var first = new FakeCard().WithFolder("ONE", Saved);
        var other = new FakeCard().WithFolder("TWO", Saved);
        bay.Cards[0] = first;
        bay.SwapCard(0, other, afterRequests: 1);
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            await client.MakeFolderAsync("mc0:/A", confirmed: true);
            await Assert.ThrowsAsync<BayCardSwappedException>(() => client.MakeFolderAsync("mc0:/B", confirmed: true));
            Assert.Equal(["TWO"], (await client.ListPathAsync("mc0:/")).Select(entry => entry.Name));
            Assert.True((await client.GetCardInfoAsync())[0].Swapped);
            await Assert.ThrowsAsync<BayCardSwappedException>(() => client.MakeFolderAsync("mc0:/C", confirmed: true));
        }

        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.False((await client.GetCardInfoAsync())[0].Swapped);
            await client.MakeFolderAsync("mc0:/D", confirmed: true);
        }

        Assert.Equal(["ONE", "A"], first.Names(string.Empty));
        Assert.Equal(["TWO", "D"], other.Names(string.Empty));
    }

    [Fact]
    public async Task ACardSwappedBetweenConnectionsIsTheNextConnectionsOwnCard()
    {
        // Loadout Bay forgets the slots when a connection ends (paths.c paths_cards_forget), and the next connection's
        // first look has nothing to compare the card with: Loadout reads it again on that connection.
        using var bay = new FakeLoadoutBay();
        var first = new FakeCard();
        var other = new FakeCard();
        bay.Cards[0] = first;
        bay.SwapCard(0, other);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.MakeFolderAsync("mc0:/A", confirmed: true);

        Assert.False((await client.GetCardInfoAsync())[0].Swapped);
        Assert.Equal(["A"], other.Names(string.Empty));
        Assert.Empty(first.Names(string.Empty));
    }

    [Fact]
    public async Task ACardSwappedWithinAConnectionAfterItsSetupRefusesItsChanges()
    {
        using var bay = new FakeLoadoutBay();
        var other = new FakeCard().WithFolder("TWO", Saved);
        bay.Cards[0] = new FakeCard().WithFolder("ONE", Saved);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal(["ONE"], (await client.ListPathAsync("mc0:/")).Select(entry => entry.Name));

        bay.SwapCard(0, other);

        await Assert.ThrowsAsync<BayCardSwappedException>(() => client.MakeFolderAsync("mc0:/A", confirmed: true));
        Assert.Equal(["TWO"], (await client.ListPathAsync("mc0:/")).Select(entry => entry.Name));
        Assert.True((await client.GetCardInfoAsync())[0].Swapped);
        Assert.Equal(["TWO"], other.Names(string.Empty));
    }

    [Fact]
    public async Task ACardInfoBeforeTheSetupIsFoundTakesASwapWithoutASign()
    {
        // CARD_INFO before the connection's first PATH command looks at the slots with nothing to compare (paths.c's
        // look counts only once the setup's baseline was taken): the swap it meets is that connection's own card.
        using var bay = new FakeLoadoutBay();
        var other = new FakeCard();
        bay.Cards[0] = new FakeCard();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        bay.SwapCard(0, other);

        var slots = await client.GetCardInfoAsync();
        await client.MakeFolderAsync("mc0:/A", confirmed: true);

        Assert.False(slots[0].Swapped);
        Assert.Equal(["A"], other.Names(string.Empty));
    }

    [Fact]
    public async Task ACardSwappedBeforeTheSetupIsFoundIsTheConnectionsOwnCard()
    {
        // The setup's own looks at the slots, at the connection's first PATH command, take the swap with nothing to
        // compare it with (paths.c's baseline): that command goes through on the card now in the slot.
        using var bay = new FakeLoadoutBay();
        var other = new FakeCard();
        bay.Cards[0] = new FakeCard();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        bay.SwapCard(0, other);

        await client.MakeFolderAsync("mc0:/A", confirmed: true);

        Assert.False((await client.GetCardInfoAsync())[0].Swapped);
        Assert.Equal(["A"], other.Names(string.Empty));
    }

    [Fact]
    public async Task APathFilesCardSetsAModeOnlyWhereThePlaceIsTheCardsQuestion()
    {
        // The older emulation, by PathFiles and the Guard function, follows PATH_SETINFO's rule as the fake cards do.
        using var bay = new FakeLoadoutBay();
        const string Starts = "A launcher starts this file.";
        bay.PathFolders.UnionWith(["mc1:", "mc1:/BOOT", "mc1:/SAVE"]);
        bay.PathFiles["mc1:/BOOT/BOOT.ELF"] = [1];
        bay.PathFiles["mc1:/SAVE/data.bin"] = [2];
        bay.Guard = (path, yes) => path == "mc1:/BOOT/BOOT.ELF" && !yes ? (BayWire.StatusCancelled, Starts)
            : path.StartsWith("mc1:/", StringComparison.Ordinal) && !yes ? (BayWire.StatusCancelled, FakeCard.CardQuestion)
            : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var launcherFile = await Assert.ThrowsAsync<BayGuardException>(() => client.SetPathInfoAsync("mc1:/BOOT/BOOT.ELF", null, null, 0x7, confirmed: true));
        var holdingOne = await Assert.ThrowsAsync<BayGuardException>(() => client.SetPathInfoAsync("mc1:/BOOT", null, null, 0x7, confirmed: true));
        await client.SetPathInfoAsync("mc1:/BOOT", Saved, Saved, 0, confirmed: true);
        await client.SetPathInfoAsync("mc1:/SAVE/data.bin", Saved, Saved, 0x7, confirmed: true);

        Assert.Equal((BayPathClass.Never, Starts), (launcherFile.Class, launcherFile.Reason));
        Assert.Equal((BayPathClass.Never, Starts), (holdingOne.Class, holdingOne.Reason));
        Assert.Equal(["mc1:/BOOT", "mc1:/SAVE/data.bin"], bay.PathInfos.Select(info => info.Path));
    }

    [Fact]
    public async Task ARequestFindingBothAFakeCardAndPathFilesFailsAndIsRecorded()
    {
        var bay = new FakeLoadoutBay();
        bay.Cards[0] = new FakeCard();
        bay.PathFolders.Add("mc0:");
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            var misuse = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("mc0:/"));

            // The fake goes on serving, on the same connection.
            Assert.Equal(BayWire.StatusInvalid, misuse.Status);
            Assert.Equal(BayCardKind.Ps2, (await client.GetCardInfoAsync())[0].Kind);
        }

        Assert.Single(bay.Misuses);
        Assert.ThrowsAny<Exception>(bay.Dispose);
    }

    [Fact]
    public async Task ACardTakenOutAfterSomeRequestsIsNoCardAndKeepsWhatWasWritten()
    {
        using var bay = new FakeLoadoutBay();
        var card = new FakeCard().WithFolder("SAVE", Saved);
        bay.Cards[0] = card;
        card.TakeOutAfter(2);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[(2 * BayWire.FileChunkMaxBytes) + 10];

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync("mc0:/SAVE/big.bin", content, confirmed: true, null));

        Assert.Equal(BayWire.StatusNoDevice, error.Status);
        Assert.Equal(BayCardKind.None, (await client.GetCardInfoAsync())[0].Kind);
        client.Dispose();
        Assert.Equal(BayWire.PathFirstChunkMaxBytes + BayWire.FileChunkMaxBytes, card.File("SAVE/big.bin")!.Length);
    }

    [Fact]
    public async Task AFullCardRefusesTheChunkPastItsRoomAndTheFileGoes()
    {
        using var bay = new FakeLoadoutBay();
        var card = new FakeCard().WithFolder("SAVE", Saved);
        card.FullAfter(100);
        bay.Cards[0] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var full = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteNewCardFileAsync("mc0:/SAVE/a.bin", new byte[200], confirmed: true, null));

        Assert.Equal(BayWire.StatusNoSpace, full.Status);
        Assert.Empty(card.Names("SAVE"));
    }

    [Fact]
    public async Task PathTreeOnAFakeCardGivesTheStrictestPlaceInside()
    {
        using var bay = new FakeLoadoutBay();
        const string Boot = "The PS2 can start from this folder.";
        bay.Cards[0] = new FakeCard { Places = path => path.StartsWith("BOOT/", StringComparison.Ordinal) ? (BayPathClass.Never, Boot) : (BayPathClass.Free, string.Empty) }
            .WithFolder("BOOT", Saved)
            .WithFile("BOOT/BOOT.ELF", new byte[10], Saved)
            .WithFolder("SAVE", Saved)
            .WithFile("SAVE/a.bin", new byte[20], Saved);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var boot = await client.CountTreeAsync("mc0:/BOOT", null);
        var save = await client.CountTreeAsync("mc0:/SAVE", null);
        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.DeletePathAsync("mc0:/BOOT", confirmed: true));

        Assert.Equal(new BayTreeCount(1, 0, 10, 0, 0, null, BayPathClass.Never, Boot, true), boot);
        Assert.Equal(new BayTreeCount(1, 0, 20, 0, 0, null, BayPathClass.Confirm, FakeCard.CardQuestion, true), save);
        Assert.Equal(BayPathClass.Never, refused.Class);
    }

    // What a write to a memory card cut by the PS2 going off may leave a file at: the first chunk is 65,400 bytes, not 64 KiB,
    // and the card's driver gets each chunk as 56 bytes, then 16 KiB at a time, its folder entry's size written at each.
    [Theory]
    [InlineData(0, new int[0])]
    [InlineData(56, new[] { 0 })]
    [InlineData(964, new[] { 0, 56 })]
    [InlineData(16_441, new[] { 0, 56, 16_440 })]
    [InlineData(65_400, new[] { 0, 56, 16_440, 32_824, 49_208 })]
    [InlineData(140_000, new[] { 0, 56, 16_440, 32_824, 49_208, 65_400, 65_456, 81_840, 98_224, 114_608, 130_936, 130_992 })]
    public void ACutLeavesANewCardFileAtTheseSizesOnly(int size, int[] cuts)
    {
        Assert.Equal(cuts, BayWire.CardFileCuts(size));

        // Loadout Bay's request buffer starts at a 64-byte boundary (control.c), the chunk after the fields in it.
        Assert.Equal(64 - ((BayWire.PathFieldsBytes + 4) % 64), BayWire.CardFirstPieceBytes);
    }

    [Fact]
    public async Task EachChunkOfANewCardFileEndsAtASizeACutLeavesItAt()
    {
        using var bay = new FakeLoadoutBay();
        bay.Cards[0] = new FakeCard().WithFolder("SAVE", Saved);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[(3 * BayWire.FileChunkMaxBytes) + 10];
        var sent = new List<long>();

        await client.WriteNewCardFileAsync("mc0:/SAVE/big.bin", content, confirmed: true, new SynchronousProgress<long>(sent.Add));

        Assert.Equal(4, sent.Count);
        Assert.Equal(content.Length, sent[^1]);
        Assert.Subset(BayWire.CardFileCuts(content.Length).Select(cut => (long)cut).ToHashSet(), sent[..^1].ToHashSet());
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
