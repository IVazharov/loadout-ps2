using Loadout.Files;

namespace Loadout.Bay;

/// <summary>
/// Files streamed to and from the PS2, how long the client waits for the changes that take long, and the fake's changes cut
/// at each step, as the PS2 going off leaves them (each place a change can be cut at).
/// </summary>
public sealed class BayStreamTests
{
    private const string Stick = "mass0:/BIG.ISO";

    private const string DiskFile = "hdd0:+OPL/BOOT.ELF";

    private const string CardFile = "mc0:/APPS/BOOT.ELF";

    private static readonly byte[] Old = Content(40_000, 1);

    private static readonly byte[] New = Content(70_000, 2);

    private static readonly byte[] Older = Content(500, 3);

    private static byte[] Content(int size, int seed)
    {
        var content = new byte[size];
        new Random(seed).NextBytes(content);
        return content;
    }

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);
        bay.PathFolders.UnionWith(["mass0:", "hdd0:+OPL"]);
        return bay;
    }

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay, FakeClock clock)
    {
        var client = await ConnectAsync(bay);
        client.Clock = clock;
        return client;
    }

    // ---- Reading into a stream ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65_536)]
    [InlineData(200_000)]
    public async Task AFileIsReadIntoAStreamWhole(int size)
    {
        using var bay = Bay();
        var content = Content(size, 4);
        bay.PathFiles[Stick] = content;
        using var client = await ConnectAsync(bay);
        using var to = new MemoryStream();
        var told = new List<long>();

        await client.ReadPathToAsync(Stick, size, to, new Told<long>(told.Add), CancellationToken.None);

        Assert.Equal(content, to.ToArray());
        Assert.Equal(size, told.LastOrDefault());
        Assert.DoesNotContain(told, bytes => bytes == 0);
    }

    // fileXio gives a read that fails part-way as the bytes before it, at 64 KB as none at all.
    [Theory]
    [InlineData(65_536, 0)]
    [InlineData(65_536, 1_000)]
    [InlineData(0, 0)]
    public async Task AReadCutShortIsAskedForOnceMoreFromWhereItEnded(uint at, int gives)
    {
        using var bay = Bay();
        var content = Content(200_000, 5);
        bay.PathFiles[Stick] = content;
        var shortAt = new HashSet<uint> { at };
        bay.PathReadLimit = (_, offset) => shortAt.Remove(offset) ? gives : null;
        using var client = await ConnectAsync(bay);
        using var to = new MemoryStream();

        await client.ReadPathToAsync(Stick, content.Length, to, null, CancellationToken.None);

        Assert.Equal(content, to.ToArray());
        Assert.Equal(1, bay.PathReads.Count(read => read.Offset == at + gives && at + gives != at) + bay.PathReads.Count(read => read.Offset == at) - 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1_000)]
    public async Task AReadShortTwiceIsTheDevicesErrorAndNeverTheFilesEnd(int gives)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(200_000, 6);
        bay.PathReadLimit = (_, offset) => offset >= 65_536 ? gives : null;
        using var client = await ConnectAsync(bay);
        using var to = new MemoryStream();

        var error = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => client.ReadPathToAsync(Stick, 200_000, to, null, CancellationToken.None));

        Assert.Equal((BayWire.StatusIo, Stick), (error.Status, error.Path));
        Assert.EndsWith(
            gives == 0 ? "BIG.ISO changed on the PS2 since Loadout listed it, or couldn't be read to its end."
                : "The PS2's USB stick gave an error. Check that it's pushed in well, then try again.",
            error.Message,
            StringComparison.Ordinal);
        Assert.Equal(3, bay.PathReads.Count);
        Assert.Equal(gives == 0 ? null : 65_536L + (2 * gives), (error as BayReadStoppedException)?.Reached);
    }

    [Fact]
    public async Task TheAskAfterAShortReadGivesTheRealError()
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(200_000, 6);
        bay.PathReadLimit = (_, offset) => offset == 65_536 ? 1_000 : null;
        bay.PathReadStatus = _ => bay.PathReads.Count == 3 ? BayWire.StatusNoDevice : 0;
        using var client = await ConnectAsync(bay);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ReadPathToAsync(Stick, 200_000, Stream.Null, null, CancellationToken.None));

        Assert.Equal((BayWire.StatusNoDevice, "Loadout Bay found no USB stick in the PS2."), (error.Status, error.Message));
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(65_536)]
    public async Task AFileLongerThanListedIsNotTakenForIt(int listed)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(1_000_000, 7);
        using var client = await ConnectAsync(bay);

        var error = await Assert.ThrowsAsync<BayFileChangedException>(() => client.ReadPathToAsync(Stick, listed, Stream.Null, null, CancellationToken.None));

        Assert.Equal(("BIG.ISO changed on the PS2 since Loadout listed it.", Stick), (error.Message, error.Path));
        Assert.Equal(BayFileChangedException.FileChanged, error.Status);
        Assert.False(Cards.Ps2CardReader.Lost(error));
        Assert.False(Cards.Ps2CardReader.DidntAnswer(error));

        // It isn't read to its end, and the connection is in step: the next file is read.
        Assert.Equal(2, bay.PathReads.Count);
        await client.ReadPathToAsync(Stick, 1_000_000, Stream.Null, null, CancellationToken.None);
    }

    [Fact]
    public async Task ACancelBetweenTwoChunksLeavesTheConnectionInStep()
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(200_000, 8);
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        using var to = new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.ReadPathToAsync(Stick, 200_000, to, new Told<long>(_ => cancel.Cancel()), cancel.Token));

        Assert.Equal((65_536, 1), (to.Length, bay.PathReads.Count));
        Assert.Equal("BIG.ISO", Assert.Single((await client.BrowseAsync("mass0:/")).Entries).Name);
    }

    // A request under way is never cut: its answer would be the next command's.
    [Fact]
    public async Task ACancelWhileAChunkIsReadWaitsForItsAnswer()
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(200_000, 8);
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                cancel.Cancel();
                Thread.Sleep(100);
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadPathToAsync(Stick, 200_000, Stream.Null, null, cancel.Token));

        Assert.Single(bay.PathReads);
        Assert.Single((await client.BrowseAsync("mass0:/")).Entries);
    }

    [Fact]
    public async Task AFileThatGotShorterSinceItWasListedSaysSoAndNotThatTheStickFailed()
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(100_000, 8);
        using var client = await ConnectAsync(bay);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ReadPathToAsync(Stick, 200_000, Stream.Null, null, CancellationToken.None));

        Assert.Equal(
            ("BIG.ISO changed on the PS2 since Loadout listed it, or couldn't be read to its end.", BayWire.StatusIo, Stick), (error.Message, error.Status, error.Path));
    }

    // Loadout Bay goes on with a file only on the stick it opened it on, so no two sticks' bytes meet.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AStickSwappedWhileAFileIsReadEndsTheRead(int chunk)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Content(400_000, 8);
        using var client = await ConnectAsync(bay);
        await client.BrowseAsync("mass0:/");
        var reads = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead && ++reads == chunk)
            {
                bay.StickMark = bay.StickMark with { Serial = 7 };
                bay.PathFiles[Stick] = Content(400_000, 9);
            }
        };
        using var to = new MemoryStream();

        // Before the first chunk nothing is open yet: a read takes the stick that is there, whole.
        if (chunk == 1)
        {
            await client.ReadPathToAsync(Stick, 400_000, to, null, CancellationToken.None);
            Assert.Equal(Content(400_000, 9), to.ToArray());
            return;
        }

        var error = await Assert.ThrowsAsync<BayStickSwappedException>(() => client.ReadPathToAsync(Stick, 400_000, to, null, CancellationToken.None));

        Assert.Equal(
            (BayWire.StatusStale, "The USB stick in the PS2 changed while Loadout read it.", Stick), (error.Status, error.Message, error.Path));
        Assert.Equal(2 * 65_536, to.Length);

        // And no change goes to that stick by what was read of the one before, on this connection.
        var change = await Assert.ThrowsAsync<BayStickSwappedException>(() => client.DeletePathAsync(Stick, confirmed: true));
        Assert.Equal("The USB stick in the PS2 changed since Loadout read it, so Loadout left it as it was.", change.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStickSwappedWhileAFileIsWrittenIsLeftAsItWas(bool atCommit)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        using (var client = await ConnectAsync(bay))
        {
            var writes = 0;
            bay.BeforePathRequest = (command, _) =>
            {
                if (atCommit ? command == BayWire.CommandPathCommit : command == BayWire.CommandPathWrite && ++writes == 2)
                {
                    // The other stick holds files of the same names, its own.
                    bay.StickMark = bay.StickMark with { Clusters = 100 };
                    bay.PathFiles[Stick] = Older;
                    bay.PathFiles[Stick + ".part"] = Older;
                }
            };

            await Assert.ThrowsAsync<BayStickSwappedException>(
                () => client.WritePathFromAsync(Stick, new MemoryStream(New), New.Length, Old.Length, confirmed: true, null, null, CancellationToken.None));
        }

        using var next = await ConnectAsync(bay);
        await next.GetConsoleInfoAsync();
        Assert.Equal((Older, Older, 2), (bay.PathFiles[Stick], bay.PathFiles[Stick + ".part"], bay.PathFiles.Count));

        // The next connection's setup finds that stick.
        await next.DeletePathAsync(Stick, confirmed: true);
    }

    // Past 2 GiB, where an int ends: the stream takes that much and no more, each byte after it checked against its offset. The
    // fake makes the bytes, so neither side holds or writes them.
    [Fact]
    public async Task AFileOf3500MegabytesIsReadPast2GibWithoutHoldingIt()
    {
        const long Size = 3_500_000_000;
        using var bay = Bay();
        bay.PathSizes[Stick] = Size;
        using var client = await ConnectAsync(bay);

        Assert.Equal((uint)Size, Assert.Single((await client.BrowseAsync("mass0:/")).Entries).Size);
        Assert.Equal(FakeLoadoutBay.MadeBytes(3_000_000_000, 70_000), await client.ReadPathRangeAsync(Stick, 3_000_000_000, 70_000));

        using var to = new Checked((1L << 31) + 1_000_000);
        await Assert.ThrowsAsync<IOException>(() => client.ReadPathToAsync(Stick, Size, to, null, CancellationToken.None));
        Assert.Equal((1L << 31) + (15 * 65_536), to.Written);
        Assert.Equal((Size, 1L), ((await client.CountTreeAsync("mass0:/", null)).Bytes, (await client.CountTreeAsync("mass0:/", null)).Files));
    }

    [Theory]
    [InlineData(uint.MaxValue)]
    [InlineData(5_000_000_000)]
    public async Task AFileOf4GibOrMoreIsNeverAskedFor(long listed)
    {
        using var bay = Bay();
        bay.PathSizes[Stick] = 5_000_000_000;
        using var client = await ConnectAsync(bay);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ReadPathToAsync(Stick, listed, Stream.Null, null, CancellationToken.None));

        Assert.Empty(bay.PathReads);
        Assert.Equal(uint.MaxValue, Assert.Single((await client.BrowseAsync("mass0:/")).Entries).Size);
        var count = await client.CountTreeAsync("mass0:/", null);
        Assert.Equal((1, Stick, 5_000_000_000), (count.BigFiles, count.FirstBig, count.Bytes));
    }

    // ---- Writing from a stream ----

    [Theory]
    [InlineData(0)]
    [InlineData(65_024)]
    [InlineData(200_000)]
    public async Task AFileIsWrittenFromAStream(int size)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        var content = Content(size, 9);
        using var client = await ConnectAsync(bay);
        var committing = 0;

        await client.WritePathFromAsync(Stick, new Trickle(content), size, Old.Length, confirmed: true, null, () => committing++, CancellationToken.None);

        Assert.Equal(content, bay.PathFiles[Stick]);
        Assert.Equal(Old, bay.PathFiles[Stick + ".bak"]);
        Assert.Equal(1, committing);
        Assert.Equal(2, bay.PathFiles.Count);
    }

    [Theory]
    [InlineData(-1, 100_000)]
    [InlineData(1, 100_000)]
    [InlineData(-1, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 65_024)]
    public async Task AStreamOfAnotherSizeReplacesNothingAndLeavesNoPart(int more, int size)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        using var client = await ConnectAsync(bay);

        var error = await Assert.ThrowsAsync<BaySourceException>(() => client.WritePathFromAsync(
            Stick, new MemoryStream(Content(size + more, 10)), size, Old.Length, confirmed: true, null, () => Assert.Fail("No commit."), CancellationToken.None));

        Assert.Equal(more < 0 ? "The file on this PC is shorter than it was." : "The file on this PC is longer than it was.", error.Message);
        Assert.Equal((Stick, Old), (Assert.Single(bay.PathFiles).Key, bay.PathFiles[Stick]));

        // The next file goes on the same connection.
        await client.WritePathFromAsync("mass0:/NEXT.BIN", new MemoryStream(New), New.Length, 0, confirmed: true, null, null, CancellationToken.None);
        Assert.Equal(New, bay.PathFiles["mass0:/NEXT.BIN"]);
    }

    // Before its first chunk a send has no .part: one that is there is another's, and stays.
    [Fact]
    public async Task ASendThatNeverBeganLeavesAnotherFilesPart()
    {
        using var bay = Bay();
        bay.PathFiles[Stick + ".part"] = Older;
        using var client = await ConnectAsync(bay);

        await Assert.ThrowsAsync<BaySourceException>(() => client.WritePathFromAsync(Stick, new MemoryStream([1]), 0, 0, true, null, null, CancellationToken.None));
        await Assert.ThrowsAsync<BaySourceException>(() => client.WritePathFromAsync(Stick, new MemoryStream([1]), 2, 0, true, null, null, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.WritePathFromAsync(Stick, new MemoryStream(New), New.Length, 0, true, null, null, new CancellationToken(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathAsync(Stick, New, true, null, new CancellationToken(true)));

        Assert.Equal(Older, bay.PathFiles[Stick + ".part"]);
    }

    [Fact]
    public async Task AStreamThatCantBeReadIsThePcsErrorAndLeavesNoPart()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        var locked = new IOException("Another program holds it.");

        var error = await Assert.ThrowsAsync<BaySourceException>(() => client.WritePathFromAsync(
            Stick, new Trickle(Content(200_000, 11)) { FailAt = 100_000, Failure = locked }, 200_000, 0, confirmed: true, null, null, CancellationToken.None));

        Assert.Same(locked, error.InnerException);
        Assert.NotEmpty(bay.PathWrites);
        Assert.Empty(bay.PathFiles);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelStopsASendAtOnceAndLeavesNoPart(bool whileReading)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        var from = new Trickle(Content(200_000, 12)) { FailAt = whileReading ? 100_000 : null, Stall = cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathFromAsync(
            Stick, from, 200_000, Old.Length, confirmed: true, new Told<long>(_ => { if (!whileReading) { cancel.Cancel(); } }), null, cancel.Token));

        Assert.NotEmpty(bay.PathWrites);
        Assert.Equal((Stick, Old), (Assert.Single(bay.PathFiles).Key, bay.PathFiles[Stick]));
        Assert.Single((await client.BrowseAsync("mass0:/")).Entries);
    }

    // Whatever the stream does with the token, and with no stream to ask: nothing is committed.
    [Theory(Timeout = 30_000)]
    [InlineData(100_000, false)]
    [InlineData(1, false)]
    [InlineData(70_000, true)]
    public async Task ACancelAfterTheLastChunkCommitsNothing(int size, bool fromMemory)
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        var progress = new Told<long>(sent =>
        {
            if (sent == size)
            {
                cancel.Cancel();
            }
        });
        void Committing() => Assert.Fail("No commit.");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fromMemory
            ? client.WritePathAsync(Stick, New, true, progress, Committing, cancel.Token)
            : client.WritePathFromAsync(Stick, new Deaf(new byte[size]), size, Old.Length, true, progress, Committing, cancel.Token));

        Assert.NotEmpty(bay.PathWrites);
        Assert.DoesNotContain(BayWire.CommandPathCommit, bay.Commands);
        Assert.Equal((Stick, Old), (Assert.Single(bay.PathFiles).Key, bay.PathFiles[Stick]));
        Assert.Single((await client.BrowseAsync("mass0:/")).Entries);
    }

    [Fact(Timeout = 30_000)]
    public async Task ACancelStopsTheLookPastTheFilesEnd()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WritePathFromAsync(
            Stick, new Trickle(Content(1_000, 12)) { FailAt = 1_000, Stall = cancel }, 1_000, 0, true, null, null, cancel.Token));

        Assert.NotEmpty(bay.PathWrites);
        Assert.Empty(bay.PathFiles);
    }

    // ---- The waits ----

    private static TimeSpan CardCopy(long bytes) => TimeSpan.FromSeconds((bytes / 45_000.0) + (bytes / 70_000.0));

    [Fact]
    public async Task ACardsRenameOf46SecondsIsWaitedFor()
    {
        using var bay = Bay();
        var clock = bay.Clock = new FakeClock();
        bay.Cards[0] = new FakeCard().WithFolder("APPS").WithFile("APPS/BOOT.ELF", new byte[1_200_000]);
        bay.Takes = (command, _) => command == BayWire.CommandPathRename ? CardCopy(1_200_000) : TimeSpan.Zero;
        using var client = await ConnectAsync(bay, clock);
        var from = clock.GetUtcNow();

        await client.RenamePathAsync(CardFile, "mc0:/APPS/OLD.ELF", confirmed: true, BayWaits.Rename(CardFile, 1_200_000));

        Assert.InRange((clock.GetUtcNow() - from).TotalSeconds, 43, 47);
        Assert.Equal(["OLD.ELF"], bay.Cards[0]!.Names("APPS"));
    }

    [Theory]
    [InlineData(900_000, 0)]
    [InlineData(500_000, 500_000)]
    [InlineData(10_000, 1_500_000)]
    public async Task ACardsCommitPast30SecondsIsWaitedFor(int size, int oldSize)
    {
        using var bay = Bay();
        var clock = bay.Clock = new FakeClock();
        var card = bay.Cards[0] = new FakeCard().WithFolder("APPS");
        if (oldSize > 0)
        {
            card.WithFile("APPS/BOOT.ELF", new byte[oldSize]);
        }

        bay.Takes = (command, _) => command == BayWire.CommandPathCommit ? CardCopy(size + oldSize) : TimeSpan.Zero;
        using var client = await ConnectAsync(bay, clock);
        var from = clock.GetUtcNow();

        await client.WritePathFromAsync(CardFile, new MemoryStream(new byte[size]), size, oldSize, confirmed: true, null, null, CancellationToken.None);

        Assert.True((clock.GetUtcNow() - from).TotalSeconds > 30);
        Assert.Equal(size, card.File("APPS/BOOT.ELF")!.Length);
    }

    // PCSX2's times on the stick, the slowest the folder's 4,000.
    [Theory]
    [InlineData(2_000, 203)]
    [InlineData(4_000, 866)]
    [InlineData(10_000, 1_393)]
    public async Task AFoldersDeleteIsWaitedForByItsFiles(int files, int seconds)
    {
        using var bay = Bay();
        var clock = bay.Clock = new FakeClock();
        bay.PathFolders.Add("mass0:/MANY");
        bay.PathFiles["mass0:/MANY/1"] = [1];
        bay.KnowsDeleteSteps = false;
        bay.Takes = (command, _) => command == BayWire.CommandPathDelete && bay.Commands.Count(seen => seen == command) == 2
            ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        using var client = await ConnectAsync(bay, clock);

        await client.DeletePathAsync("mass0:/MANY", confirmed: true, BayWaits.Delete("mass0:/MANY", files, 0));

        Assert.DoesNotContain("mass0:/MANY", bay.PathFolders);
    }

    [Fact]
    public async Task AnAnswerThatNeverComesIsALostOneAfterTheWait()
    {
        using var bay = Bay();
        var clock = bay.Clock = new FakeClock();
        bay.PathFiles[Stick] = Old;
        using var client = await ConnectAsync(bay, clock);

        // The time passes while the command is served; its answer comes well after the client gave up.
        bay.BeforePathRequest = (_, _) =>
        {
            clock.Advance(BayWaits.Rename(Stick, Old.Length));
            Thread.Sleep(200);
        };

        var error = await Assert.ThrowsAsync<LoadoutBayException>(
            () => client.RenamePathAsync(Stick, "mass0:/NEW.ISO", confirmed: true, BayWaits.Rename(Stick, Old.Length)));

        Assert.Equal((true, "Loadout Bay did not answer within 30 seconds."), (error.TimedOut, error.Message));
    }

    [Fact]
    public void AStepOfADeleteIsWaitedForByItsOneFile()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.DeleteStep(DiskFile, 4_000_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30 + 400), BayWaits.DeleteStep(Stick, 4_000_000_000));

        // The deletes of one step and its reads of a big folder take their time however small its files are.
        Assert.Equal(TimeSpan.FromSeconds(90), BayWaits.DeleteStep(Stick, 0));
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.DeleteStep(DiskFile, 0));
        Assert.Equal(30 + (8 * 1024 * 1024 / 20_000.0), BayWaits.DeleteStep(CardFile, 4_000_000_000).TotalSeconds, 3);
    }

    [Fact]
    public void TheWaitsGrowOnACardAlone()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.Commit(DiskFile, 3_000_000_000, 3_000_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.Rename(Stick, 3_000_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30 + 5), BayWaits.Commit(CardFile, 60_000, 40_000));
        Assert.Equal(TimeSpan.FromSeconds(30 + 60), BayWaits.Rename("MC1:/X", 1_200_000));
        Assert.Equal(TimeSpan.FromSeconds(30 + 50), BayWaits.Delete(Stick, 100, 1_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30 + 50 + 50), BayWaits.Delete(CardFile, 100, 1_000_000));
    }

    // ---- Changes cut at each step ----

    // Every file there after a cut at each step in turn of one change, until it isn't cut any more, each on a PS2 of its own.
    private static async Task<List<string>> CutsAsync(Func<FakeLoadoutBay> make, Func<LoadoutBayClient, Task> change, Func<FakeLoadoutBay, string> state)
    {
        var states = new List<string>();
        for (var step = 1; ; step++)
        {
            using var bay = make();
            using (var client = await ConnectAsync(bay))
            {
                bay.CutAfterSteps(step);
                var failure = await Record.ExceptionAsync(() => change(client));
                if (failure is null)
                {
                    Assert.False(bay.WasCut);
                    states.Add("done: " + state(bay));
                    return states;
                }

                Assert.IsType<LoadoutBayException>(failure);
            }

            // What the next connection finds.
            using var next = await ConnectAsync(bay);
            await next.GetConsoleInfoAsync();
            Assert.True(bay.WasCut);
            states.Add(state(bay));
        }
    }

    private static string Says(byte[]? content) =>
        content is null ? "none" : content.Length == 0 ? "empty" : content.AsSpan().SequenceEqual(Old) ? "old" : content.AsSpan().SequenceEqual(New) ? "new" : content.AsSpan().SequenceEqual(Older) ? "older"
        : New.AsSpan().StartsWith(content) ? "short new" : Old.AsSpan().StartsWith(content) ? "short old" : "?";

    private static string Says(Func<string, byte[]?> file) => Says(file("")) + ", .bak " + Says(file(".bak")) + ", .part " + Says(file(".part"));

    // Rows 2 to 4: the old file whole beside a .part; no file of the name, the old one its .bak and the new one the .part, both
    // whole; the new file.
    // On the stick each rename is two writes, both names there between them (row 4a), and a .part still open lists as empty: its driver notes the
    // size only as the file is closed.
    [Theory]
    [InlineData(DiskFile, false)]
    [InlineData("mass0:/BOOT.ELF", true)]
    public async Task AReplaceOnTheHardDiskOrTheStickCutAtEachStepLeavesTheOldFileOrTheNew(string path, bool onStick)
    {
        FakeLoadoutBay Make()
        {
            var bay = Bay();
            bay.PathFiles[path] = Old;
            bay.PathFiles[path + ".bak"] = Older;
            return bay;
        }

        var states = await CutsAsync(Make, client => client.WritePathAsync(path, New, confirmed: true), bay => Says(end => bay.PathFiles.GetValueOrDefault(path + end)));

        Assert.Equal(
            [
                .. onStick ? (string[])["old, .bak older, .part empty", "old, .bak older, .part empty"] : ["old, .bak older, .part short new", "old, .bak older, .part new"],
                "old, .bak none, .part new",
                .. onStick ? (string[])["old, .bak old, .part new"] : [],
                "none, .bak old, .part new",
                .. onStick ? (string[])["new, .bak old, .part new"] : [],
                "new, .bak old, .part none",
                "done: new, .bak old, .part none",
            ],
            states);
    }

    // Row 4a: neither of the two names is deleted, nor the folder they are in, nor is one written over: they share their clusters.
    [Fact]
    public async Task BothNamesOfARenameCutOnTheStickStay()
    {
        using var bay = Bay();
        bay.PathFolders.Add("mass0:/A");
        bay.PathFiles["mass0:/A/B.ELF"] = Old;
        using (var client = await ConnectAsync(bay))
        {
            // Its two chunks, then the first of its first rename's two writes.
            bay.CutAfterSteps(3);
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync("mass0:/A/B.ELF", New, confirmed: true));
        }

        using var next = await ConnectAsync(bay);
        foreach (var path in new[] { "mass0:/A/B.ELF", "mass0:/A/B.ELF.bak", "mass0:/A" })
        {
            Assert.Equal(BayWire.StatusBusy, (await Assert.ThrowsAsync<LoadoutBayException>(() => next.DeletePathAsync(path, confirmed: true))).Status);
        }

        Assert.Equal(BayWire.StatusBusy, (await Assert.ThrowsAsync<LoadoutBayException>(() => next.WritePathAsync("mass0:/A/B.ELF", New, confirmed: true))).Status);
        Assert.Equal((Old, Old), (bay.PathFiles["mass0:/A/B.ELF"], bay.PathFiles["mass0:/A/B.ELF.bak"]));
        Assert.Equal(Old, await next.ReadPathAsync("mass0:/A/B.ELF"));
    }

    [Theory]
    [InlineData("mass0:/BOOT.ELF")]
    [InlineData(CardFile)]
    public async Task AnOlderPartGoesBeforeTheFirstChunk(string path)
    {
        FakeLoadoutBay Make()
        {
            var bay = Bay();
            if (path == CardFile)
            {
                bay.Cards[0] = new FakeCard().WithFolder("APPS").WithFile("APPS/BOOT.ELF.part", Older);
            }
            else
            {
                bay.PathFiles[path + ".part"] = Older;
            }

            return bay;
        }

        var states = await CutsAsync(
            Make,
            client => client.WritePathAsync(path, New.AsMemory(0, 100), confirmed: true),
            bay => Says(path == CardFile ? bay.Cards[0]!.File("APPS/BOOT.ELF.part") : bay.PathFiles.GetValueOrDefault(path + ".part")));

        // The stick lists the new one as empty until it is closed.
        Assert.Equal(["none", path == CardFile ? "short new" : "empty"], states.Take(2));
    }

    // Row 6: a card's replace copies the old file to its .bak and the .part to the name, so either may be short, and one whole
    // version is always there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplaceOnACardCutAtEachStepAlwaysLeavesAWholeVersion(bool fakeCard)
    {
        FakeLoadoutBay Make()
        {
            var bay = Bay();
            if (fakeCard)
            {
                bay.Cards[0] = new FakeCard().WithFolder("APPS").WithFile("APPS/BOOT.ELF", Old).WithFile("APPS/BOOT.ELF.bak", Older);
                return bay;
            }

            bay.PathFolders.UnionWith(["mc0:", "mc0:/APPS"]);
            bay.PathFiles[CardFile] = Old;
            bay.PathFiles[CardFile + ".bak"] = Older;
            return bay;
        }

        var states = await CutsAsync(
            Make,
            client => client.WritePathAsync(CardFile, New, confirmed: true),
            bay => Says(end => fakeCard ? bay.Cards[0]!.File("APPS/BOOT.ELF" + end) : bay.PathFiles.GetValueOrDefault(CardFile + end)));

        Assert.Equal(
            [
                "old, .bak older, .part short new",
                "old, .bak older, .part new",
                "old, .bak none, .part new",
                "old, .bak empty, .part new",
                "old, .bak short old, .part new",
                "old, .bak old, .part new",
                "none, .bak old, .part new",
                "empty, .bak old, .part new",
                "short new, .bak old, .part new",
                "new, .bak old, .part new",
                "new, .bak old, .part none",
                "done: new, .bak old, .part none",
            ],
            states.Where((state, i) => i == 0 || state != states[i - 1]));
        Assert.True(states.Count > 14, "Each piece of a copy is a step.");
    }

    [Fact]
    public async Task ARenameOnACardCutAtEachStepKeepsTheOldNameUntilTheNewIsWhole()
    {
        FakeLoadoutBay Make()
        {
            var bay = Bay();
            bay.Cards[0] = new FakeCard().WithFolder("APPS").WithFile("APPS/BOOT.ELF", Old);
            return bay;
        }

        var states = await CutsAsync(
            Make,
            client => client.RenamePathAsync(CardFile, "mc0:/APPS/B.ELF", confirmed: true),
            bay => Says(bay.Cards[0]!.File("APPS/BOOT.ELF")) + " to " + Says(bay.Cards[0]!.File("APPS/B.ELF")));

        Assert.Equal(["old to empty", "old to short old", "old to old", "none to old", "done: none to old"], states.Distinct());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoldersDeleteCutAtEachStepLeavesWhatItHadntReached(bool fakeCard)
    {
        string[] files = ["a", "b.ELF", "sub/c", "z"];
        var folder = fakeCard ? "mc0:/F" : "hdd0:+OPL/F";
        FakeLoadoutBay Make()
        {
            var bay = Bay();
            if (fakeCard)
            {
                bay.Cards[0] = new FakeCard { Places = at => at == "F/b.ELF" ? (BayPathClass.Confirm, "Started.") : (BayPathClass.Free, string.Empty) }
                    .WithFolder("F").WithFile("F/a", [1]).WithFile("F/b.ELF", [2]).WithFolder("F/sub").WithFile("F/sub/c", [3]).WithFile("F/z", [4]);
                return bay;
            }

            bay.PathFolders.UnionWith([folder, folder + "/sub"]);
            bay.KeepsAsBak = path => path == folder + "/b.ELF";
            foreach (var file in files)
            {
                bay.PathFiles[folder + "/" + file] = [1];
            }

            return bay;
        }

        string State(FakeLoadoutBay bay) => string.Join(
            ' ',
            fakeCard
                ? bay.Cards[0]!.Names("F").Concat(bay.Cards[0]!.Names("F/sub").Select(name => "sub/" + name)).Order(StringComparer.Ordinal)
                : bay.PathFiles.Keys.Concat(bay.PathFolders).Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal)).Select(path => path[(folder.Length + 1)..]).Order(StringComparer.Ordinal));

        var states = await CutsAsync(Make, client => client.DeletePathAsync(folder, confirmed: true), State);

        // On a card the file kept is copied to its .bak first.
        Assert.Equal(
            [
                "b.ELF sub sub/c z",
                .. fakeCard ? (string[])["b.ELF b.ELF.bak sub sub/c z"] : [],
                "b.ELF.bak sub sub/c z",
                "b.ELF.bak sub z",
                "b.ELF.bak z",
                "b.ELF.bak",
                "done: b.ELF.bak",
            ],
            states.Distinct());
    }

    // Once a folder's delete keeps a file, every .bak in it stays, the older ones too, with the folders they are in
    // (paths_walk_delete); with nothing to keep, they go as any file.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AFoldersDeleteThatKeepsAFileLeavesEveryBak(bool fakeCard, bool keeps)
    {
        var folder = fakeCard ? "mc0:/F" : "hdd0:+OPL/F";
        string[] files = ["b.ELF", "b.ELF.bak", "q.BAK", "sub/r.bak", "gone/x", "z"];
        using var bay = Bay();
        if (fakeCard)
        {
            bay.Cards[0] = new FakeCard { Places = at => keeps && at == "F/b.ELF" ? (BayPathClass.Confirm, "Started.") : (BayPathClass.Free, string.Empty) }
                .WithFolder("F").WithFolder("F/sub").WithFolder("F/gone");
        }
        else
        {
            bay.PathFolders.UnionWith([folder, folder + "/sub", folder + "/gone"]);
            bay.KeepsAsBak = path => keeps && path == folder + "/b.ELF";
        }

        for (var i = 0; i < files.Length; i++)
        {
            if (fakeCard)
            {
                bay.Cards[0]!.WithFile("F/" + files[i], [(byte)i]);
            }
            else
            {
                bay.PathFiles[folder + "/" + files[i]] = [(byte)i];
            }
        }

        using var client = await ConnectAsync(bay);
        await client.DeletePathAsync(folder, confirmed: true);

        byte[]? File(string name) => fakeCard ? bay.Cards[0]!.File("F/" + name) : bay.PathFiles.GetValueOrDefault(folder + "/" + name);
        bool Folder(string name) => fakeCard ? bay.Cards[0]!.Info("F" + name) is not null : bay.PathFolders.Contains(folder + name);
        Assert.Equal((keeps, keeps, false), (Folder(string.Empty), Folder("/sub"), Folder("/gone")));
        Assert.Equal(keeps ? ["b.ELF.bak", "q.BAK", "sub/r.bak"] : [], files.Where(file => File(file) is not null));

        // The .bak is the file kept, no longer the older one.
        Assert.Equal(keeps ? [0] : null, File("b.ELF.bak"));
    }

    // Loadout Bay reads the folder again as it deletes, so its listing may fail with part of it gone.
    [Theory]
    [InlineData(false, 4, 4)]
    [InlineData(false, 5, 4)]
    [InlineData(false, 7, 2)]
    [InlineData(true, 4, 4)]
    [InlineData(true, 7, 2)]
    public async Task AFoldersDeleteWhoseListingFailsHalfWayLeavesTheRest(bool fakeCard, int after, int left)
    {
        using var bay = Bay();
        var card = new FakeCard().WithFolder("F");
        bay.PathFolders.UnionWith(["mass0:", "mass0:/F"]);
        for (var i = 0; i < 4; i++)
        {
            card.WithFile("F/" + i, [1]);
            bay.PathFiles["mass0:/F/" + i] = [1];
        }

        bay.Cards[0] = card;
        var folder = fakeCard ? "mc0:/F" : "mass0:/F";
        int Left() => fakeCard ? card.Names("F").Count : bay.PathFiles.Count;
        using var client = await ConnectAsync(bay);
        bay.FailListingAfter(after);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.DeletePathAsync(folder, confirmed: true));

        Assert.Equal((BayWire.StatusIo, left), (error.Status, Left()));
        await client.DeletePathAsync(folder, confirmed: true);
        Assert.Equal(0, Left());
    }

    [Fact]
    public async Task APartALostConnectionLeavesGoesAsLoadoutBayRemovesIt()
    {
        using var bay = Bay();
        bay.PathFiles[Stick] = Old;
        bay.HangUpOn = (BayWire.CommandPathWrite, 2);
        using (var client = await ConnectAsync(bay))
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(Stick, New, confirmed: true));
        }

        using var next = await ConnectAsync(bay);
        await next.GetConsoleInfoAsync();
        Assert.Equal(Stick, Assert.Single(bay.PathFiles).Key);
    }

    // Tells what it is told at once, on the thread that tells it.
    private sealed class Told<T>(Action<T> tell) : IProgress<T>
    {
        public void Report(T value) => tell(value);
    }

    // A stream whose bytes come a few at a time, and at FailAt fail with Failure, or stop until Stall is cancelled, which it does itself.
    private sealed class Trickle(byte[] content) : MemoryStream(content)
    {
        public int? FailAt { get; init; }

        public Exception? Failure { get; init; }

        public CancellationTokenSource? Stall { get; init; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= FailAt)
            {
                if (Failure is not null)
                {
                    throw Failure;
                }

                var never = Task.Delay(Timeout.Infinite, cancellationToken);
                Stall!.Cancel();
                await never;
            }

            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 7_000)], cancellationToken);
        }
    }

    // A stream that doesn't hear a cancel.
    private sealed class Deaf(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer, CancellationToken.None);
    }

    // Takes a made file's bytes up to a size, those past 2 GiB checked against their offsets, then fails.
    private sealed class Checked(long most) : MemoryStream
    {
        public long Written { get; private set; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Written + buffer.Length > most)
            {
                throw new IOException("Full.");
            }

            Assert.True(Written < 1L << 31 || buffer.Span.SequenceEqual(FakeLoadoutBay.MadeBytes(Written, buffer.Length)));
            Written += buffer.Length;
            return ValueTask.CompletedTask;
        }
    }
}
