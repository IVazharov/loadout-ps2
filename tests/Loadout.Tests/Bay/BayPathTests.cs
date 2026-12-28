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

    // The speed test's files of 2 GiB and more, which no byte array holds, go from a stream read in order, in the chunks a
    // file in memory goes in, a stream that gives fewer bytes than asked included; one that ends early, and a length past
    // PATH_WRITE's 4-byte offsets, send nothing.
    [Fact]
    public async Task AFileFromAStreamIsWrittenInTheChunksOfOneFromMemory()
    {
        using var bay = BayWithApp();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[(2 * BayWire.FileChunkMaxBytes) + 1234];
        new Random(12).NextBytes(content);
        var sent = new List<long>();

        await client.WritePathAsync(Elf, new TrickleStream(content), content.Length, confirmed: false, new SynchronousProgress<long>(sent.Add));

        Assert.Equal(content, await client.ReadPathAsync(Elf));
        Assert.Equal(3, bay.Commands.Count(command => command == BayWire.CommandPathWrite));
        Assert.Equal([BayWire.PathFirstChunkMaxBytes, BayWire.PathFirstChunkMaxBytes + BayWire.FileChunkMaxBytes, content.Length], sent);
        Assert.False(bay.PathFiles.ContainsKey(Elf + ".part"));

        var commands = bay.Commands.Count;
        await Assert.ThrowsAsync<EndOfStreamException>(
            () => client.WritePathAsync(App + "/short.bin", new MemoryStream(new byte[10]), 20, confirmed: false, null));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.WritePathAsync(App + "/big.bin", new MemoryStream(), (long)uint.MaxValue + 1, confirmed: false, null));
        Assert.Equal(commands, bay.Commands.Count);
    }

    // Every PATH_WRITE chunk starts on a 512-byte sector, so no chunk shares a sector with the one before: PCSX2's hard disk
    // answered the read of the sector a chunk ended in from its image before that chunk was in it, and the hard disk's file
    // system reads that sector back to add the next chunk's bytes, so up to 376 bytes of a chunk's end were lost.
    // Sizes about the first chunk's end and the next one's, from memory and from a stream, on the hard disk, the
    // stick and a memory card; the first request still fits an older Loadout Bay's 64 KiB + 128, every later one 66,048.
    [Theory]
    [InlineData(Elf, 1, false)]
    [InlineData(Elf, 512, true)]
    [InlineData(Elf, 65_024, false)]
    [InlineData(Elf, 65_025, false)]
    [InlineData(Elf, 65_400, true)]
    [InlineData(Elf, 65_401, false)]
    [InlineData(Elf, 65_536, true)]
    [InlineData(Elf, 65_537, false)]
    [InlineData(Elf, 130_560, false)]
    [InlineData(Elf, 130_561, true)]
    [InlineData(Elf, (2 * 65_536) + 7, false)]
    [InlineData(Elf, (2 * 65_536) + 7, true)]
    [InlineData("mass0:/P4/a.bin", (2 * 65_536) + 7, false)]
    [InlineData("mass0:/P4/a.bin", (3 * 65_536) + 7, true)]
    [InlineData("mc0:/SAVE/a.bin", (2 * 65_536) + 7, false)]
    [InlineData("mc0:/SAVE/new.bin", (2 * 65_536) + 7, false)]
    public async Task EveryPathWriteChunkStartsOnASector(string path, int size, bool fromStream)
    {
        using var bay = BayWithApp();
        bay.PathFolders.Add("mass0:/P4");
        var card = new FakeCard().WithFolder("SAVE", Saved);
        bay.Cards[0] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var content = new byte[size];
        new Random(size).NextBytes(content);

        if (path.EndsWith("/new.bin", StringComparison.Ordinal))
        {
            await client.WriteNewCardFileAsync(path, content, confirmed: true, null);
        }
        else if (fromStream)
        {
            await client.WritePathAsync(path, new TrickleStream(content), content.Length, confirmed: true, null);
        }
        else
        {
            await client.WritePathAsync(path, content, confirmed: true);
        }

        var writes = bay.PathWrites.Where(write => write.Path == path).ToList();
        Assert.NotEmpty(writes);
        Assert.All(writes, write => Assert.Equal(0u, write.Offset % 512));
        Assert.Equal(size, writes.Sum(write => write.Length));
        Assert.True(BayWire.PathFieldsBytes + 4 + writes[0].Length <= BayWire.FileChunkMaxBytes + 128);
        Assert.All(writes, write => Assert.True(BayWire.PathFieldsBytes + 4 + write.Length <= BayWire.MaxRequestBytes));
        Assert.Equal(content, path.StartsWith("mc0:", StringComparison.Ordinal) ? card.File(path["mc0:/".Length..]) : bay.PathFiles[path]);
    }

    // The same past 2 GiB and up to 4 GiB less a byte, PATH_WRITE's last offset, as the speed test's stream writes go: each
    // chunk Loadout sends starts on a sector, and every one but the first is 64 KiB, 128 sectors.
    [Fact]
    public void PathWriteChunksStartOnASectorUpTo4GiB()
    {
        for (long offset = 0; offset < uint.MaxValue; offset += BayWire.PathChunkMaxBytes(offset))
        {
            Assert.Equal(0, offset % 512);
            Assert.True(offset == 0 || BayWire.PathChunkMaxBytes(offset) == BayWire.FileChunkMaxBytes);
        }

        Assert.Equal(0, BayWire.PathFirstChunkMaxBytes % 512);
    }

    // A stream that gives at most 1,000 bytes a read.
    private sealed class TrickleStream(byte[] content) : MemoryStream(content)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1000));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1000)], cancellationToken);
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

        // The first chunk is the most whole sectors whose request fits such a Bay's 64 KiB + 128 (65,024 bytes, 127 sectors).
        Assert.True(BayWire.PathFieldsBytes + 4 + BayWire.PathFirstChunkMaxBytes <= BayWire.FileChunkMaxBytes + 128);
        Assert.True(BayWire.PathFieldsBytes + 4 + BayWire.PathFirstChunkMaxBytes + 512 > BayWire.FileChunkMaxBytes + 128);
        Assert.Equal(65_024, BayWire.PathFirstChunkMaxBytes);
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
    [InlineData(BayWire.StatusAccessDenied, "The PS2 starts from these files, and changing them can stop it from starting.")]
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
        Assert.StartsWith("Loadout Bay never renames Test to Loadout-Bay.", renamed.Message, StringComparison.Ordinal);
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
        bay.Guard = (_, confirmed) => confirmed ? (0, string.Empty) : (BayWire.StatusCancelled, "The PS2's start-up menu starts this file.");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var write = await Assert.ThrowsAsync<BayGuardException>(() => client.WritePathAsync(Elf, new byte[] { 9 }, confirmed: false));
        var delete = await Assert.ThrowsAsync<BayGuardException>(() => client.DeletePathAsync(Elf, confirmed: false));

        Assert.Equal(BayPathClass.Confirm, write.Class);
        Assert.Equal("The PS2's start-up menu starts this file.", write.Reason);
        Assert.Equal(BayWire.StatusCancelled, write.Status);
        Assert.Equal(BayPathClass.Confirm, delete.Class);
        Assert.Equal([1, 2, 3], bay.PathFiles[Elf]);
        Assert.Equal((BayPathClass.Confirm, "The PS2's start-up menu starts this file."), await client.ClassifyPathAsync(Elf));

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
    [InlineData("hdd0:+OPL/APPS/x.elf", BayWire.StatusNoSpace, "There isn't room for x.elf in its partition on the PS2.")]
    [InlineData("mc1:/SAVE/x.bin", BayWire.StatusNoSpace, "There isn't room for x.bin on the memory card.")]
    [InlineData("mass0:/APPS/x.elf", BayWire.StatusNoSpace, "There isn't room for x.elf on the USB stick.")]
    [InlineData(
        "mc0:/SAVE/x.bin",
        BayWire.StatusNameTooLong,
        "A name in SAVE/x.bin on memory card 1 is too long for a memory card: a name there has at most 31 letters, and a file Loadout Bay writes at most 26.")]
    [InlineData(
        "hdd0:+OPL/APPS/x.elf",
        BayWire.StatusNameTooLong,
        "A name in APPS/x.elf in +OPL is too long for the PS2: a file Loadout Bay writes has at most 59 letters in its name.")]
    public async Task AFailureOnAMemoryCardOrTheUsbStickNamesItsDevice(string path, int status, string message)
    {
        using var bay = new FakeLoadoutBay { Guard = (_, _) => (status, string.Empty) };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(path, new byte[1], confirmed: false));

        Assert.Equal(message, failure.Message);
        Assert.Equal((status, path), (failure.Status, failure.Path));
    }

    // The file is BOOT.ELF, where the folder of X should be, so X alone would be the wrong name to give.
    [Fact]
    public async Task APathThroughAFileNamesTheWholeWay()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mass0:");
        bay.PathFiles["mass0:/BOOT.ELF"] = [1];
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("mass0:/BOOT.ELF"));
        Assert.Equal("Part of BOOT.ELF on the USB stick is a file where a folder should be.", failure.Message);

        bay.Guard = (_, _) => (BayWire.StatusBadOplPartition, string.Empty);
        failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync("mass0:/BOOT.ELF/X", new byte[1], confirmed: true));
        Assert.Equal("Part of BOOT.ELF/X on the USB stick is a file where a folder should be.", failure.Message);
    }

    [Fact]
    public async Task TheDatesOfAFileOffACardNameTheFileAloneAndTheLogItsPath()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mass0:");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SetPathInfoAsync("mass0:/A/x.bin", null, null, 0, confirmed: true));

        Assert.Equal("Loadout Bay sets dates only on a memory card's files, and x.bin isn't on one.", failure.Message);
        Assert.Equal("mass0:/A/x.bin", failure.Path);
        Assert.Equal(failure.Message + " (mass0:/A/x.bin)", failure.LogText);
        Assert.Equal("No path.", new LoadoutBayException("No path.").LogText);

        // The same of any exception, for a line of Logs that takes several kinds.
        Assert.Equal(failure.LogText, LoadoutBayException.LogTextOf(failure));
        Assert.Equal("The disk is full.", LoadoutBayException.LogTextOf(new IOException("The disk is full.")));
    }

    [Fact]
    public async Task AFolderOnAMemoryCardIsNotRenamed()
    {
        using var bay = new FakeLoadoutBay { Guard = (_, _) => (BayWire.StatusNotSupported, string.Empty) };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RenamePathAsync("mc1:/SAVE", "mc1:/SAVE2", confirmed: true));

        Assert.Equal("Loadout Bay renames only files on a memory card, and SAVE is a folder.", failure.Message);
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
        Assert.Equal("Loadout Bay renames only within one folder, and " + Files.Place.Located(Elf) + " is in another.", elsewhere.Message);
        Assert.Equal(BayWire.StatusNotFound, missing.Status);
        Assert.Contains("nothing at a.elf", missing.Message, StringComparison.Ordinal);
        Assert.Empty(bay.PathFiles);
        Assert.DoesNotContain("hdd0:+OPL/APPS/New", bay.PathFolders);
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
        // A game's file with a ':' in its name, which a memory card's driver keeps (since 0.12.0-dev.231).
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
        "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is."u8.CopyTo(payload.AsSpan(40));
        "mass0:/APPS/Pok%C3%A9mon/film.iso"u8.CopyTo(payload.AsSpan(40 + BayWire.PathReasonBytes));

        Assert.Equal(424, BayWire.PathTreeReplyBytes);
        Assert.Equal(
            new BayTreeCount(
                5, 3, (9L << 30) + 3030, 2, 2, "mass0:/APPS/Pok%C3%A9mon/film.iso", BayPathClass.Never,
                "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is.", true),
            BayWire.ReadPathTree(payload));
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathTree(payload.AsSpan(1)));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), 3);
        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathTree(payload));
    }

    // A reply shorter than asked is asked again at the offset it reached, and only an empty one ends the range early: at the
    // file's end, one request more.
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
            [(Elf, 1_000u, 65_536u), (Elf, 66_536u, 14_464u), (Elf, 120_000u, 65_536u), (Elf, 160_000u, 60_000u), (Elf, 165_000u, 10u)],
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
        Assert.Equal([0u, 65_536u, 131_072u, 150_000u], bay.PathReads.Select(request => request.Offset));
    }

    // A reply shorter than asked in the middle of a file, as fileXio gives a read the USB stick's driver failed partway, is
    // asked again at the offset it reached, never taken for the file's end: a run in PCSX2 took 446,971,956 bytes of a
    // 2 GiB file for the whole when the stick was pulled. Here the rest comes once asked again, for a range and a whole file.
    [Fact]
    public async Task AShortReplyInTheMiddleIsAskedAgainAndTheRestRead()
    {
        using var bay = BayWithApp();
        var content = new byte[200_000];
        new Random(7).NextBytes(content);
        bay.PathFiles[Elf] = content;
        var shortAt = new HashSet<uint> { 65_536 };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 32_820 : null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(content, await client.ReadPathRangeAsync(Elf, 0, content.Length));
        Assert.Equal([0u, 65_536u, 98_356u, 163_892u], bay.PathReads.Select(request => request.Offset));

        bay.PathReads.Clear();
        shortAt.Add(65_536);
        Assert.Equal(content, await client.ReadPathAsync(Elf));
        Assert.Equal([0u, 65_536u, 98_356u, 163_892u, 200_000u], bay.PathReads.Select(request => request.Offset));
    }

    // A short reply and then an error, as a USB stick taken out mid-read gives (-ENODEV at the next ask), is that error, for a
    // range and a whole file: never the bytes before it as the file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AShortReplyThenAnErrorIsThatError(bool range)
    {
        const string Stick = "mass0:/P4/two.bin";
        using var bay = BayWithApp();
        bay.PathFolders.Add("mass0:/P4");
        bay.PathFiles[Stick] = new byte[200_000];
        var pulled = false;
        bay.PathReadLimit = (_, offset) =>
        {
            if (offset != 65_536)
            {
                return null;
            }

            pulled = true;
            return 32_820;
        };
        bay.PathReadStatus = _ => pulled ? BayWire.StatusNoDevice : 0;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => range ? client.ReadPathRangeAsync(Stick, 0, 200_000) : client.ReadPathAsync(Stick));

        Assert.Equal(BayWire.StatusNoDevice, error.Status);
        Assert.Equal("Loadout Bay found no USB stick in the PS2.", error.Message);
        Assert.Equal([0u, 65_536u, 98_356u], bay.PathReads.Select(request => request.Offset));
    }

    // A reader that has the size the file's folder lists ends at a shorter reply that reaches it, with no request more, so a
    // save's small files still take one request each; a shorter reply before it is asked again.
    [Fact]
    public async Task AReadThatKnowsTheListedSizeEndsThereWithNoRequestMore()
    {
        using var bay = BayWithApp();
        var content = new byte[150_000];
        new Random(8).NextBytes(content);
        bay.PathFiles[Elf] = content;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(content, await client.ReadPathAsync(Elf, content.Length, null, CancellationToken.None));
        Assert.Equal([0u, 65_536u, 131_072u], bay.PathReads.Select(request => request.Offset));

        bay.PathReads.Clear();
        var shortAt = new HashSet<uint> { 65_536 };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 1_000 : null;
        Assert.Equal(content, await client.ReadPathAsync(Elf, content.Length, null, CancellationToken.None));
        Assert.Equal([0u, 65_536u, 66_536u, 132_072u], bay.PathReads.Select(request => request.Offset));
    }

    // A file the device reads short of its listed size every time, as a driver failing at the same place gives it: the short
    // reply is asked again, the empty one ends it, and a reader that must have the whole file (WholeFile) compares the total
    // with the size listed and fails with the device's read error. A memory card's file that reads short by design (its size
    // on the card before its bytes, a cut write's) still ends that way, with no error, for the card's reader to judge.
    [Fact]
    public async Task AFileThatReadsShortOfItsListedSizeEveryTimeEndsAtTheEmptyReply()
    {
        const string Stick = "mass0:/P4/conf.cfg";
        using var bay = BayWithApp();
        bay.PathFolders.Add("mass0:/P4");
        bay.PathFiles[Stick] = new byte[200_000];
        bay.FailReads(Stick, 100_000);
        var card = new FakeCard().WithFolder("SAVE", Saved);
        card.PutUnreadable("SAVE/data.bin", 70_000, new byte[40_000], Saved);
        bay.Cards[0] = card;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => WholeFile.ReadAsync(client, Stick, 200_000, CancellationToken.None));

        Assert.Equal(BayWire.StatusIo, error.Status);
        Assert.Equal("The PS2's USB stick gave an error. Check that it's pushed in well, then try again.", error.Message);
        Assert.Equal([0u, 65_536u, 100_000u, 0u, 65_536u, 100_000u], bay.PathReads.Select(request => request.Offset));

        bay.PathReads.Clear();
        Assert.Equal(40_000, (await Ps2CardReader.ReadFileAsync(client, "mc0:/SAVE/data.bin", 70_000, CancellationToken.None)).Length);
        Assert.Equal([0u, 40_000u, 0u, 40_000u], bay.PathReads.Select(request => request.Offset));
    }

    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    // What fileXio gives a read of 64 KiB at an offset of the file at path with a bad 512-byte sector at bad, as Loadout Bay's
    // reply buffer has it: the 52 bytes before the buffer's next 64-byte boundary, then 16 KiB at a time, the piece that
    // meets the bad sector dropped with everything after it, nothing at all where the 52 bytes meet it, and no error.
    internal static Func<string, uint, int?> BadSector(string path, long bad) => (asked, offset) =>
    {
        if (asked != path)
        {
            return null;
        }

        bool Meets(long from, long to) => from < bad + 512 && to > bad;
        if (Meets(offset, offset + 52))
        {
            return 0;
        }

        for (long from = offset + 52; from < offset + BayWire.FileReadChunkBytes; from += 16_384)
        {
            if (Meets(from, Math.Min(from + 16_384, offset + BayWire.FileReadChunkBytes)))
            {
                return (int)(from - offset);
            }
        }

        return null;
    };

    private static string Bytes(long count) => count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    // A bad spot on the USB stick, read as fileXio reads it: the reply short at the failed piece, the ask again short at the
    // next one (52 bytes), and the read ends there with an error that names the offset it reached, and with the listed size
    // how far of it it read, in three requests; dev.271 asked again 52 bytes on each time, 634 requests for WholeFile.
    [Theory]
    [InlineData("listed")]
    [InlineData("unlisted")]
    [InlineData("range")]
    public async Task ABadSpotOnTheStickEndsTheReadWithAnErrorInThreeRequests(string read)
    {
        const string Stick = "mass0:/P4/bad.bin";
        using var bay = BayWithApp();
        bay.PathFolders.Add("mass0:/P4");
        bay.PathFiles[Stick] = new byte[200_000];
        bay.PathReadLimit = BadSector(Stick, 81_920);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<BayReadStoppedException>(() => read switch
        {
            "listed" => WholeFile.ReadAsync(client, Stick, 200_000, CancellationToken.None),
            "unlisted" => client.ReadPathAsync(Stick),
            _ => client.ReadPathRangeAsync(Stick, 0, 200_000),
        });

        Assert.Equal(BayWire.StatusIo, error.Status);
        Assert.Equal(65_640, error.Reached);
        Assert.Equal(
            (read == "listed"
                ? "Loadout Bay could read only " + Bytes(65_640) + " of the " + Bytes(200_000) + " bytes of bad.bin."
                : "Loadout Bay could read bad.bin only up to byte " + Bytes(65_640) + ".")
            + " The PS2's USB stick gave an error. Check that it's pushed in well, then try again.",
            error.Message);
        Assert.Equal([0u, 65_536u, 65_588u], bay.PathReads.Select(request => request.Offset));
    }

    // A bad page on a memory card, read as fileXio reads it: the card's reader still gets the bytes before it, right, for it
    // to judge the file short by, in two requests a read and four in all; dev.271 crawled on 52 bytes at a time, 316
    // requests.
    [Fact]
    public async Task ABadPageOnACardGivesTheCardsReaderTheBytesBeforeItInFourRequests()
    {
        const string Data = "mc0:/SAVE/data.bin";
        using var bay = BayWithApp();
        var content = new byte[100_000];
        new Random(9).NextBytes(content);
        bay.Cards[0] = new FakeCard().WithFolder("SAVE", Saved).WithFile("SAVE/data.bin", content, Saved);
        bay.PathReadLimit = BadSector(Data, 40_960);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var read = await Ps2CardReader.ReadFileAsync(client, Data, content.Length, CancellationToken.None);

        Assert.Equal(content[..32_872], read);
        Assert.Equal([0u, 32_820u, 0u, 32_820u], bay.PathReads.Select(request => request.Offset));
    }

    // A file whose ask again reaches the size its folder lists, short, ends there whole: that is the file's end, not a second
    // short reply in a row. Without the listed size two short replies in a row are an error.
    [Fact]
    public async Task AShortReplyAskedAgainThatReachesTheListedSizeIsTheFilesEnd()
    {
        using var bay = BayWithApp();
        var content = new byte[150_000];
        new Random(11).NextBytes(content);
        bay.PathFiles[Elf] = content;
        var shortAt = new HashSet<uint>();
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 1_000 : null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        shortAt.Add(131_072);
        Assert.Equal(content, await client.ReadPathAsync(Elf, content.Length, null, CancellationToken.None));
        Assert.Equal([0u, 65_536u, 131_072u, 132_072u], bay.PathReads.Select(request => request.Offset));

        bay.PathReads.Clear();
        shortAt.Add(131_072);
        var error = await Assert.ThrowsAsync<BayReadStoppedException>(() => client.ReadPathAsync(Elf));
        Assert.Equal(150_000, error.Reached);
        Assert.Equal([0u, 65_536u, 131_072u, 132_072u], bay.PathReads.Select(request => request.Offset));
    }

    // Two short replies with a whole one between them aren't in a row: each is asked again and the file read whole, for a
    // range and a whole file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShortRepliesWithAWholeOneBetweenAreEachAskedAgain(bool range)
    {
        using var bay = BayWithApp();
        var content = new byte[300_000];
        new Random(12).NextBytes(content);
        bay.PathFiles[Elf] = content;
        var shortAt = new HashSet<uint> { 65_536, 132_072 };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 1_000 : null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(content, range ? await client.ReadPathRangeAsync(Elf, 0, content.Length) : await client.ReadPathAsync(Elf));

        uint[] asked = [0, 65_536, 66_536, 132_072, 133_072, 198_608, 264_144];
        Assert.Equal(range ? asked : [.. asked, 300_000], bay.PathReads.Select(request => request.Offset));
    }

    // A file its folder's plain listing leaves out, its name outside the segment rules ('#'), is read by WholeFile with no
    // size to go by: a short reply mid-file is asked again and the rest read to the empty reply, never taken for its end; a
    // bad spot ends it with the error, which names the offset it reached.
    [Fact]
    public async Task AFileItsListingLeavesOutIsReadToTheEmptyReply()
    {
        const string Odd = "mass0:/P4/a%23b.cfg";
        using var bay = BayWithApp();
        bay.PathFolders.Add("mass0:/P4");
        var content = new byte[200_000];
        new Random(10).NextBytes(content);
        bay.PathFiles[Odd] = content;
        var shortAt = new HashSet<uint> { 65_536 };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 32_820 : null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Empty(await client.ListPathAsync("mass0:/P4"));

        Assert.Equal(content, await WholeFile.ReadAsync(client, Odd, CancellationToken.None));
        Assert.Equal([0u, 65_536u, 98_356u, 163_892u, 200_000u], bay.PathReads.Where(request => request.Path == Odd).Select(request => request.Offset));

        bay.PathReads.Clear();
        bay.PathReadLimit = BadSector(Odd, 81_920);
        var error = await Assert.ThrowsAsync<BayReadStoppedException>(() => WholeFile.ReadAsync(client, Odd, CancellationToken.None));
        Assert.Equal(
            "Loadout Bay could read a#b.cfg only up to byte " + Bytes(65_640) + ". The PS2's USB stick gave an error. Check that it's pushed in well, then try again.",
            error.Message);
        Assert.Equal([0u, 65_536u, 65_588u], bay.PathReads.Select(request => request.Offset));
    }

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
        const string Starts = "The PS2's start-up menu starts this file.";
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
        const string Starts = "The PS2's start-up menu starts this file.";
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

    // What a write to a memory card cut by the PS2 going off may leave a file at: the first chunk is 65,024 bytes, not 64 KiB
    // (65,400 before 0.12.0-dev.271), and the card's driver gets each chunk as 56 bytes, then 16 KiB at a time, its folder
    // entry's size written at each.
    [Theory]
    [InlineData(0, new int[0])]
    [InlineData(56, new[] { 0 })]
    [InlineData(964, new[] { 0, 56 })]
    [InlineData(16_441, new[] { 0, 56, 16_440 })]
    [InlineData(65_024, new[] { 0, 56, 16_440, 32_824, 49_208 })]
    [InlineData(65_400, new[] { 0, 56, 16_440, 32_824, 49_208, 65_024, 65_080 })]
    [InlineData(140_000, new[] { 0, 56, 16_440, 32_824, 49_208, 65_024, 65_080, 81_464, 97_848, 114_232, 130_560, 130_616 })]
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
