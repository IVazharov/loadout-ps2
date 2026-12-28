using Loadout.Bay;

namespace Loadout.SpeedTest;

public sealed class PathCommandsTests
{
    // Every name of a folder is listed, as a path carries it, so a console test sees all a card holds and the next command can
    // take what it printed: a save with ':' in a file's name, GTA: LCS's, was missing before.
    [Fact]
    public async Task PathListListsEveryNameAsThePathCarriesItAndSaysWhichNoPathCan()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0-dev.238");
        var time = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc);
        bay.Cards[0] = new FakeCard()
            .WithFolder("BESLES-54135S0", time)
            .WithFile("BESLES-54135S0/icon.sys", new byte[964], time)
            .WithFile("BESLES-54135S0/lcs: 1", new byte[10], time)
            .WithFile("BESLES-54135S0/caf" + (char)0xE9, new byte[20], time)
            .WithFile("BESLES-54135S0/what?", new byte[30], time);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();

        Assert.Equal(0, await PathCommands.ListAsync(client, "mc0:/BESLES-54135S0", to));

        var lines = to.ToString().Split(to.NewLine);
        Assert.Equal(
            [
                "  icon.sys | 964 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417",
                "  lcs%3A 1 | 10 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is lcs: 1",
                "  caf%E9 | 20 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is caf" + (char)0xE9,
                "  what%3F | 30 bytes | 2026-12-17 09:30:00 UTC | mode 0x8417 | its name is what?; no path can carry it, so no command takes it",
            ],
            lines[..4]);
        Assert.StartsWith("4 entries; ", lines[4], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mc0:/", "BASLUS-21005KH2S00", true, "  BASLUS-21005KH2S00/ | folder | no time")]
    [InlineData("hdd0:+OPL", "APPS", true, "  APPS/ | folder | no time")]
    [InlineData("mass0:/", "a:b", false, "  a%3Ab | 5 bytes | no time | its name is a:b; no path can carry it, so no command takes it")]
    [InlineData("mc0:/", "\u0001\u0002", false, "  %01%02 | 5 bytes | no time | no path can carry it, so no command takes it")]
    public void AListLineGivesTheNameInItsPathForm(string folder, string name, bool isFolder, string line) =>
        Assert.Equal(line, PathCommands.ListLine(folder, new BayPathEntry(name, isFolder, 5, null) { Wire = BayWire.EscapeName(name), OddName = !BayWire.IsPathName(name) }));

    // OPL's partition: the bytes ps2/src/opljob.h reads, each field where docs/bay-protocol.md says.
    [Fact]
    public void AnOplRequestHasItsFieldsWhereLoadoutBayReadsThem()
    {
        var move = PathCommands.OplRequest(1024, "+OPL2", "+OPL", "2027-01-04", "0123456789abcdef", confirmed: true);
        Assert.Equal(108, move.Length);
        Assert.Equal([1, 0, 0, 0, 0, 4, 0, 0], move[..8]);
        Assert.Equal("+OPL2", Field(move, 8, 36));
        Assert.Equal("+OPL", Field(move, 44, 36));
        Assert.Equal("2027-01-04", Field(move, 80, 12));
        Assert.Equal("0123456789abcdef", Field(move, 92, 16));
        var back = PathCommands.OplRequest(null, "+OPL", "+OPL2", "", "ab", confirmed: false);
        Assert.Equal(104, back.Length);
        Assert.Equal([0, 0, 0, 0], back[..4]);
        Assert.Equal("+OPL", Field(back, 4, 36));
        Assert.Equal("+OPL2", Field(back, 40, 36));
        Assert.Equal("ab", Field(back, 88, 16));
        Assert.Throws<ArgumentException>(() => PathCommands.OplRequest(null, new string('A', 36), "+OPL", "", "ab", confirmed: true));

        static string Field(byte[] request, int at, int size) => System.Text.Encoding.ASCII.GetString(request, at, size).TrimEnd('\0');
    }

    [Fact]
    public void AnOplStatusIsPrintedInOneLine()
    {
        var reply = new byte[328];
        Assert.Equal(
            "not running, no job, step=none, may cancel=0, files=0/0, bytes=0/0, state=none, why=none, status=0, removed=0, id=",
            PathCommands.OplStatusText(reply));
        uint[] words = [1, 1, 3, 1, 7, 253, 5_000_000, 0, 130_000_000, 0, 1, 6, unchecked((uint)-28), 1];
        for (var i = 0; i < words.Length; i++)
        {
            BitConverter.TryWriteBytes(reply.AsSpan(i * 4), words[i]);
        }

        "0123456789abcdef"u8.CopyTo(reply.AsSpan(56));
        "ART/a%23.png"u8.CopyTo(reply.AsSpan(72));
        Assert.Equal(
            "running, move, step=copy, may cancel=1, files=7/253, bytes=5000000/130000000, state=moving, why=room, status=-28, removed=1, id=0123456789abcdef, path=ART/a%23.png",
            PathCommands.OplStatusText(reply));
        Assert.Throws<FormatException>(() => PathCommands.OplStatusText(reply.AsSpan(1)));
    }

    // place space prints a place's room as one compares it with Windows': bytes and GiB, the unit, and the stick's
    // serial as vol shows it.
    [Fact]
    public async Task PlaceSpacePrintsAPlacesRoom()
    {
        using var bay = new FakeLoadoutBay();
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(15_999_991_808, 8_192_000_000, 8192, true, 0x5A3C1E07);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();

        Assert.Equal(0, await PathCommands.PlaceSpaceAsync(client, "mass0:/", to));

        Assert.Matches(
            @"^mass0:/: 15999991808 bytes in all \(14\.90 GiB\), 8192000000 free \(7\.63 GiB\), counted in units of 8192 bytes; serial 5A3C-1E07; answered in \d+\.\d\d s\.$",
            to.ToString().TrimEnd());
    }

    // part list prints the disk's figures beside FREE_SPACE's, so one sees that they agree, and each partition on a line,
    // its name as a path command takes it.
    [Fact]
    public async Task PartListPrintsTheDiskAndItsPartitions()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(80418240, 0))
        {
            Partitions =
            [
                new("__mbr", 128, FakePartitionKind.Mbr), FakePartition.Gap(128), new("+OPL", 256), new("PP.SLUS-20043.HDL.ONE", 512, FakePartitionKind.Game),
                new("+Pok\u00C3\u00A9", 1024), new(string.Empty, 1024), new("__linux.1", 1024, FakePartitionKind.Other),
            ],
            PartitionLimit = 8388608,
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter { NewLine = "\n" };

        Assert.Equal(0, await PathCommands.PartListAsync(client, to));

        Assert.Matches(
            @"^Hard disk: 41174138880 bytes \(38\.35 GiB\); listed in \d+\.\d\d s\.\n"
                + @"Free: 134217728 bytes \(0\.13 GiB\) in no partition; FREE_SPACE says 0 \(0\.00 GiB\)\.\n"
                + @"New partitions must end within 4294967296 bytes \(4\.00 GiB\)\.\n"
                + @"Fits in one piece now, in MB: 128; the largest piece is 1024 MB\.\n"
                + @"1 games, 4 other partitions:\n"
                + @"  \+OPL \| files \| 256 MB in 1 \| files may change \| can't be removed: OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it\.\n"
                + @"  \+Pok%C3%A9 \| files \| 1024 MB in 1 \| files may change \| may be removed\n"
                + @"  \(no name\) \| files \| 1024 MB in 1 \| read only \| can't be removed: This partition has no name, so Loadout leaves it as it is\.\n"
                + @"  __linux\.1 \| other \| 1024 MB in 1 \| files may change \| can't be removed: Another system lives here, and Loadout leaves it alone\.\n$",
            to.ToString());
    }

    // part check and part repair: what the list is, the reason under it, and 0 only for a whole one.
    [Fact]
    public async Task PartRepairPrintsWhatTheListIs()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(80418240, 0))
        {
            Partitions = [new("__mbr", 128, FakePartitionKind.Mbr), new("+OPL", 128), new("PP.SLUS-20043.HDL.ONE", 256, FakePartitionKind.Game)],
            PartitionListState = BayPartitionListState.Repairable,
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter { NewLine = "\n" };

        Assert.Equal(1, await PathCommands.PartRepairAsync(client, confirmed: false, to));
        Assert.Equal(0, await PathCommands.PartRepairAsync(client, confirmed: true, to));
        bay.PartitionListState = BayPartitionListState.Broken;
        Assert.Equal(1, await PathCommands.PartRepairAsync(client, confirmed: true, to));

        Assert.Equal([0U, 1U, 1U], bay.PartitionRepairs);
        Assert.Matches(
            @"^The hard disk's list is repairable \(part repair --confirmed\): 1 games, 1 other partitions; answered in \d+\.\d\d s\.\n"
                + @"Kind: the last entry didn't end the list\.\n"
                + @"The end of the hard disk's list .* can repair its end\.\n"
                + @"If a game or a partition that Loadout can't see .* may write over it\.\n"
                + @"The hard disk's list is whole, repaired now: 1 games, 1 other partitions; answered in \d+\.\d\d s\.\n"
                + @"Kind: the last entry didn't end the list\.\n"
                + @"The hard disk's list is broken, and Loadout Bay doesn't repair it: 1 games, 1 other partitions; answered in \d+\.\d\d s\.\n"
                + @"The hard disk's list .* leaves it as it is\.\n$",
            to.ToString());
    }

    [Theory]
    [InlineData(BayPartitionRepairKind.Last, 1, 0, "the last entry isn't there", "the last entry isn't there", "Loadout found no game")]
    [InlineData(BayPartitionRepairKind.Gap, 0, 1, "a gap; 1 games and 0 other partitions after it come back with the repair", "a gap; 1 games and 0 other partitions after it are back", "If a game")]
    public async Task PartRepairPrintsWhichRepairAListNeedsAndWhatItMayLeaveOut(
        BayPartitionRepairKind kind, int games, int gamesBack, string before, string after, string warning)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(80418240, 0))
        {
            Partitions = [new("__mbr", 128, FakePartitionKind.Mbr), new("+OPL", 128), new("PP.SLUS-20043.HDL.ONE", 256, FakePartitionKind.Game)],
            PartitionListState = BayPartitionListState.Repairable,
            PartitionRepairKind = kind,
            PartitionsAfterTheGap = (gamesBack, 0),
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter { NewLine = "\n" };

        Assert.Equal(1, await PathCommands.PartRepairAsync(client, confirmed: false, to));
        Assert.Equal(0, await PathCommands.PartRepairAsync(client, confirmed: true, to));

        var lines = to.ToString().Split('\n');
        Assert.StartsWith($"The hard disk's list is repairable (part repair --confirmed): {games} games, 1 other partitions;", lines[0], StringComparison.Ordinal);
        Assert.Equal($"Kind: {before}.", lines[1]);
        Assert.StartsWith(warning, lines[3], StringComparison.Ordinal);
        Assert.StartsWith("The hard disk's list is whole, repaired now: 1 games, 1 other partitions;", lines[4], StringComparison.Ordinal);
        Assert.Equal([$"Kind: {after}.", string.Empty], lines[5..]);
    }

    // part remove takes a name as part list prints it, and sends one without a % as it is, so a test can send Loadout Bay a
    // name it must refuse.
    [Theory]
    [InlineData("+OPL2", "+OPL2")]
    [InlineData("+Pok%C3%A9", "+Pok\u00C3\u00A9")]
    [InlineData(" +OPL2", " +OPL2")]
    [InlineData("+OPL2,x", "+OPL2,x")]
    public void APartitionsNameIsTakenAsTheListPrintsIt(string typed, string name) => Assert.Equal(name, PathCommands.PartitionName(typed));

    [Fact]
    public void APlaceLineSaysWhatItDoesntKnow()
    {
        Assert.Equal(
            "mc0:/: total not known, 8192000 free (0.01 GiB), counted in units of 1024 bytes; answered in 1.50 s.",
            PathCommands.PlaceLine("mc0:/", new BayPlaceSpace(0, 8_192_000, 1024, true, 0), TimeSpan.FromSeconds(1.5)));
        Assert.Equal(
            "hdd0:+LINUX: 1073741824 bytes in all (1.00 GiB), can't be opened: not prepared for files; answered in 0.25 s.",
            PathCommands.PlaceLine("hdd0:+LINUX", new BayPlaceSpace(1L << 30, 0, 0, false, 0), TimeSpan.FromSeconds(0.25)));
    }

    // place space --watch keeps one connection while the stick is swapped, prints the new stick, and then has Loadout Bay
    // refuse a folder on it.
    [Fact]
    public async Task PlaceSpaceWatchSeesAStickSwappedAndHasAChangeRefused()
    {
        using var bay = new FakeLoadoutBay();
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(15_999_991_808, 8_192_000_000, 8192, true, 0x5A3C1E07);
        var asked = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPlaceSpace && ++asked == 3)
            {
                bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(31_000_000_000, 1_000_000_000, 16384, true, 0x11112222);
                bay.StickSwapped = true;
            }
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();

        var result = await PathCommands.PlaceWatchAsync(client, "mass0:/", TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(50), to);

        var lines = to.ToString().Split(to.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(0, result);
        Assert.Equal(3, lines.Length);
        Assert.Contains("serial 5A3C-1E07", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("After ", lines[1], StringComparison.Ordinal);
        Assert.Contains("serial 1111-2222", lines[1], StringComparison.Ordinal);
        Assert.Equal(
            "Making mass0:/LOADOUT-SWAP-CHECK was refused: The USB stick in the PS2 changed since Loadout read it, so Loadout left it as it was. (status -133)",
            lines[2]);
        Assert.DoesNotContain("mass0:/LOADOUT-SWAP-CHECK", bay.PathFolders);
    }

    // path rm and path mv wait by what they delete or copy: here past 30 seconds each.
    [Fact]
    public async Task PathRmAndMvWaitByWhatTheyChange()
    {
        using var bay = new FakeLoadoutBay { Clock = new FakeClock() };
        bay.PathFolders.UnionWith(["mass0:", "mass0:/F"]);
        for (var i = 0; i < 100; i++)
        {
            bay.PathFiles["mass0:/F/" + i] = [1];
        }

        bay.Cards[0] = new FakeCard().WithFile("A", new byte[1_000_000]);
        bay.Takes = (command, _) => command switch
        {
            BayWire.CommandPathDelete => TimeSpan.FromSeconds(75),
            BayWire.CommandPathRename => TimeSpan.FromSeconds(70),
            _ => TimeSpan.Zero,
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        client.Clock = bay.Clock;

        await PathCommands.DeleteAsync(client, "mass0:/F", confirmed: true);
        await PathCommands.RenameAsync(client, "mc0:/A", "mc0:/B", confirmed: true);

        Assert.Empty(bay.PathFiles);
        Assert.Equal(["B"], bay.Cards[0]!.Names(string.Empty));
    }

    // path get reads a file a range at a time, each read at the offset the one before ended, into the stream as it comes, and
    // gives its size and SHA-256: an empty file, one that ends at a range's end, and one a byte past it. A reply shorter than
    // asked in the middle, as fileXio gives a read the USB stick's driver failed partway, is asked again and the rest read.
    [Theory]
    [InlineData(0)]
    [InlineData(2 * 64 * 1024)]
    [InlineData((2 * 64 * 1024) + 1)]
    public async Task PathGetReadsAFileARangeAtATime(int size)
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS"]);
        var content = new byte[size];
        new Random(size).NextBytes(content);
        bay.PathFiles["hdd0:+OPL/APPS/a.bin"] = content;
        var shortAt = new HashSet<uint> { 64 * 1024 };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? 1_000 : null;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        using var output = new MemoryStream();
        var read = new List<long>();

        var (bytes, sha256) = await PathCommands.GetIntoAsync(client, "hdd0:+OPL/APPS/a.bin", output, 64 * 1024, new Reporter<long>(read.Add));

        Assert.Equal(size, bytes);
        Assert.Equal(content, output.ToArray());
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant(), sha256);
        Assert.Equal(size, read.LastOrDefault());
    }

    // path get of a file a USB stick taken out mid-read cuts short, its last reply short and the next ask -ENODEV: the read
    // fails with the stick's words, and says first how far it came, never giving a size and SHA-256 that look whole.
    [Fact]
    public async Task PathGetThatFailsSaysHowFarItRead()
    {
        const string Path = "mass0:/P4/two.bin";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mass0:/P4");
        bay.PathFiles[Path] = new byte[200_000];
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
        bay.PathReadStatus = path => pulled && path == Path ? BayWire.StatusNoDevice : 0;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();
        var errors = new StringWriter();

        var error = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => PathCommands.GetAsync(client, Path, "-", Stream.Null, to, errors));

        Assert.Equal(BayWire.StatusNoDevice, error.Status);
        Assert.Equal("Loadout Bay found no USB stick in the PS2.", error.Message);
        Assert.Equal("The read of mass0:/P4/two.bin stopped after 98356 bytes." + errors.NewLine, errors.ToString());
        Assert.Empty(to.ToString());
    }

    // path get compares what it read with the size the file's folder lists: a device that fails a read at the same place every
    // time gives a short reply and then an empty one, with no error, and that is a failure, not the file; the whole file is
    // read as before, its size and SHA-256 said.
    [Fact]
    public async Task PathGetOfAFileShortOfItsListedSizeFails()
    {
        const string Path = "mass0:/P4/conf.bin";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mass0:/P4");
        var content = new byte[200_000];
        new Random(3).NextBytes(content);
        bay.PathFiles[Path] = content;
        bay.FailReads(Path, 100_000, times: 1);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();
        var errors = new StringWriter();

        Assert.Equal(1, await PathCommands.GetAsync(client, Path, "-", Stream.Null, to, errors));

        Assert.Equal("Read 100000 bytes of mass0:/P4/conf.bin, but its folder lists 200000: the read ended early." + errors.NewLine, errors.ToString());
        Assert.Empty(to.ToString());

        Assert.Equal(0, await PathCommands.GetAsync(client, Path, "-", Stream.Null, to, errors));
        var sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
        Assert.Matches(@"^Read 200000 bytes into - in [0-9]+\.[0-9] s, SHA-256 " + sha256 + @"\.$", to.ToString().TrimEnd());
    }

    // The USB stick's FAT finds a name in any case, so path get compares a file typed in another case with the size its
    // folder lists under its own: one that reads short is a failure there too, never a whole file.
    [Fact]
    public async Task PathGetComparesAStickFileTypedInAnotherCaseWithItsListedSize()
    {
        const string Path = "mass0:/P4/CONF.BIN";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("mass0:/P4");
        bay.PathFiles["mass0:/P4/conf.bin"] = new byte[200_000];
        bay.FailReads(Path, 100_000, times: 1);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();
        var errors = new StringWriter();

        Assert.Equal(1, await PathCommands.GetAsync(client, Path, "-", Stream.Null, to, errors));

        Assert.Equal("Read 100000 bytes of mass0:/P4/CONF.BIN, but its folder lists 200000: the read ended early." + errors.NewLine, errors.ToString());
        Assert.Empty(to.ToString());
    }

    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    [Fact]
    public async Task PlaceSpaceWatchOfTheSameStickChangesNothing()
    {
        using var bay = new FakeLoadoutBay();
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(15_999_991_808, 8_192_000_000, 8192, true, 0x5A3C1E07);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var to = new StringWriter();

        Assert.Equal(0, await PathCommands.PlaceWatchAsync(client, "mass0:/", TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(50), to));

        Assert.Single(to.ToString().Split(to.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.DoesNotContain(bay.PathRequests, request => request.Command == BayWire.CommandPathMkdir);
    }
}
