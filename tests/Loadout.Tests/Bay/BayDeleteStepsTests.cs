using System.Buffers.Binary;
using System.Net.Sockets;

namespace Loadout.Bay;

/// <summary>PATH_DELETE in steps: a folder's delete that goes on, tells how far it is, and stops between two answers.</summary>
public sealed class BayDeleteStepsTests
{
    private const string Disk = "hdd0:+MEDIA/F";
    private const string Stick = "mass0:/F";
    private const string Card = "mc0:/F";

    // A folder of 5 files, a folder of 2 more files and an empty one, two places an answer.
    private static FakeLoadoutBay Bay(string folder)
    {
        var bay = new FakeLoadoutBay { DeletePlacesAReply = 2 };
        string[] files = ["a", "b", "c", "d", "e", "sub/f", "sub/g"];
        if (folder == Card)
        {
            var card = new FakeCard().WithFolder("F").WithFolder("F/none").WithFolder("F/sub");
            foreach (var file in files)
            {
                card.WithFile("F/" + file, [1]);
            }

            bay.Cards[0] = card;
            return bay;
        }

        bay.PathFolders.UnionWith(["hdd0:+MEDIA", "mass0:", folder, folder + "/none", folder + "/sub"]);
        foreach (var file in files)
        {
            bay.PathFiles[folder + "/" + file] = [1];
        }

        return bay;
    }

    private static int Left(FakeLoadoutBay bay, string folder) => folder == Card
        ? bay.Cards[0]!.Under("F").Count(entry => !entry.IsFolder)
        : bay.PathFiles.Keys.Count(path => path.StartsWith(folder + "/", StringComparison.Ordinal));

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static int Deletes(FakeLoadoutBay bay) => bay.Commands.Count(command => command == BayWire.CommandPathDelete);

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFoldersDeleteGoesOnUntilItIsDoneAndTellsHowFarItIs(string folder)
    {
        using var bay = Bay(folder);
        using var client = await ConnectAsync(bay);
        var seen = new List<BayDeleteProgress>();

        var done = await client.DeletePathAsync(folder, confirmed: true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(seen.Add));

        Assert.Equal(new BayDeleteProgress(7, 2, 7, 2, true), done);
        // The last folder of a step goes with what was in it.
        Assert.Equal(folder == Card ? [2L, 4L, 6L, 8L, 9L] : [2L, 4L, 6L, 9L], seen.Select(step => step.FilesGone + step.FoldersGone));
        Assert.All(seen, step => Assert.Equal((7L, 2L), (step.Files, step.Folders)));
        Assert.Equal(seen.Count - 1, seen.FindIndex(step => step.Done));
        Assert.Equal(0, Left(bay, folder));
        Assert.Equal([folder], bay.PathDeletes);
        Assert.Equal(seen.Count, Deletes(bay));
        // Only the first starts one: the folder is judged once.
        Assert.Equal(
            [BayWire.PathFlagConfirmed | BayWire.PathFlagSteps, .. Enumerable.Repeat(BayWire.PathFlagConfirmed | BayWire.PathFlagSteps | BayWire.PathFlagGoOn, seen.Count - 1)],
            bay.PathRequests.Where(request => request.Command == BayWire.CommandPathDelete).Select(request => request.Flags));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task AFileOrASmallFolderIsOneExchange(string folder)
    {
        using var bay = Bay(folder);
        bay.DeletePlacesAReply = 50;
        using var client = await ConnectAsync(bay);

        Assert.Equal(new BayDeleteProgress(1, 0, 1, 0, true), await client.DeletePathAsync(folder + "/a", true, BayWaits.Reply, null));
        Assert.Equal(new BayDeleteProgress(6, 2, 6, 2, true), await client.DeletePathAsync(folder, true, BayWaits.Reply, null));

        Assert.Equal(2, Deletes(bay));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ACancelStopsBetweenTwoStepsAndSaysHowManyAreGone(string folder)
    {
        using var bay = Bay(folder);
        using var client = await ConnectAsync(bay);
        using var stop = new CancellationTokenSource();

        var stopped = await Assert.ThrowsAsync<BayDeleteStoppedException>(() => client.DeletePathAsync(
            folder, true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(_ => stop.Cancel()), cancellationToken: stop.Token));

        Assert.Equal((2L, 7L, false), (stopped.Reached.FilesGone + stopped.Reached.FoldersGone, stopped.Reached.Files, stopped.Reached.Done));
        Assert.Equal(1, Deletes(bay));
        var left = Left(bay, folder);
        Assert.InRange(left, 5, 6);

        // In step: the rest is listed, and deleted again.
        Assert.NotEmpty(await client.ListPathAsync(folder));
        Assert.Equal(left, (await client.DeletePathAsync(folder, true, BayWaits.Reply, null))!.FilesGone);
        Assert.Equal(0, Left(bay, folder));
    }

    // Pressed while Loadout Bay deletes: its answer is waited for, so the caller hears of what that step took too.
    [Fact]
    public async Task ACancelInTheMiddleOfAStepWaitsForItsAnswer()
    {
        using var bay = Bay(Disk);
        using var client = await ConnectAsync(bay);
        using var stop = new CancellationTokenSource();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                stop.Cancel();
                Thread.Sleep(200);
            }
        };

        var stopped = await Assert.ThrowsAsync<BayDeleteStoppedException>(() => client.DeletePathAsync(Disk, true, stop.Token));

        Assert.Equal((2L, 5), (stopped.Reached.FilesGone, Left(bay, Disk)));
        Assert.NotEmpty(await client.ListPathAsync(Disk));
    }

    [Fact]
    public async Task ACancelBeforeTheFirstStepSendsNothingAndOneAfterTheLastIsTooLate()
    {
        using var bay = Bay(Disk);
        bay.DeletePlacesAReply = 50;
        using var client = await ConnectAsync(bay);
        var none = await Assert.ThrowsAsync<BayDeleteStoppedException>(() => client.DeletePathAsync(Disk, true, new CancellationToken(true)));
        Assert.Equal((0L, 0), (none.Reached.FilesGone, Deletes(bay)));

        using var stop = new CancellationTokenSource();
        var done = await client.DeletePathAsync(Disk, true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(_ => stop.Cancel()), cancellationToken: stop.Token);

        Assert.True(done!.Done);
    }

    // Changed between two steps, as a stick is on a PC: what the judging didn't see stays, and the caller hears how many went.
    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Stick, false)]
    [InlineData(Stick, true)]
    [InlineData(Card, true)]
    public async Task AChangeBetweenTwoStepsEndsTheDelete(string folder, bool swapped)
    {
        using var bay = Bay(folder);
        using var client = await ConnectAsync(bay);
        var seen = new List<BayDeleteProgress>();
        var asked = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command != BayWire.CommandPathDelete || ++asked != 2)
            {
                return;
            }

            if (!swapped)
            {
                bay.PathFiles[folder + "/zz"] = [9];
            }
            else if (folder == Stick)
            {
                bay.StickMark = new(1, 2, 3);
            }
            else
            {
                bay.SwapCard(0, Bay(Card).Cards[0]);
            }
        };

        var error = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => client.DeletePathAsync(
            folder, true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(seen.Add)));

        Assert.Equal(BayWire.StatusStale, error.Status);
        Assert.Equal(folder == Stick, error is BayStickSwappedException);
        Assert.Equal(folder == Card, error is BayCardSwappedException);
        Assert.Equal(2, seen[^1].FilesGone + seen[^1].FoldersGone);
        Assert.Equal(2, asked);
        Assert.NotEqual(0, Left(bay, folder));
    }

    [Fact]
    public async Task AStepThatFailsTellsHowManyWentBeforeIt()
    {
        using var bay = Bay(Stick);
        using var client = await ConnectAsync(bay);
        bay.FailListingAfter(9 + 4);
        var seen = new List<BayDeleteProgress>();

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.DeletePathAsync(
            Stick, true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(seen.Add)));

        Assert.Equal(BayWire.StatusIo, error.Status);
        Assert.Equal(7 - Left(bay, Stick), seen[^1].FilesGone);
        Assert.True(seen.Count > 1);
    }

    // Any other command between two steps ends the delete; a "go on" without one, of another path or with another yes deletes
    // nothing.
    [Theory]
    [InlineData(false, Disk, true, 0)]
    [InlineData(true, Disk, true, BayWire.StatusInvalid)]
    [InlineData(false, Disk + "/sub", true, BayWire.StatusInvalid)]
    [InlineData(false, Disk, false, BayWire.StatusInvalid)]
    public async Task AGoOnIsOfTheDeleteThatPaused(bool between, string path, bool confirmed, int expected)
    {
        using var bay = Bay(Disk);
        using var raw = new TcpClient();
        await raw.ConnectAsync("127.0.0.1", bay.Port);
        var hello = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(hello, BayWire.ProtocolVersion);
        Assert.Equal(0, await AskAsync(raw, BayWire.CommandHello, hello));
        Assert.Equal(0, await AskAsync(raw, BayWire.CommandPathDelete, Request(Disk, true, BayWire.PathFlagSteps)));
        if (between)
        {
            Assert.Equal(0, await AskAsync(raw, BayWire.CommandConsoleInfo, []));
        }

        var left = Left(bay, Disk);
        Assert.Equal(expected, await AskAsync(raw, BayWire.CommandPathDelete, Request(path, confirmed, BayWire.PathFlagSteps | BayWire.PathFlagGoOn)));

        Assert.Equal(expected == 0, Left(bay, Disk) < left);
    }

    private static byte[] Request(string path, bool confirmed, uint flags)
    {
        var request = BayWire.WritePathRequest(path, confirmed, 0);
        request[0] |= (byte)flags;
        return request;
    }

    private static async Task<int> AskAsync(TcpClient raw, uint command, byte[] request)
    {
        var message = new byte[BayWire.HeaderBytes + request.Length];
        BayWire.WriteHeader(message, command, request.Length);
        request.CopyTo(message, BayWire.HeaderBytes);
        await raw.GetStream().WriteAsync(message);
        var header = new byte[BayWire.HeaderBytes];
        await raw.GetStream().ReadExactlyAsync(header);
        var (status, length) = BayWire.ReadReplyHeader(header);
        await raw.GetStream().ReadExactlyAsync(new byte[length]);
        return status;
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    // A Loadout Bay that doesn't know the steps deletes in one go, waited for as before.
    [Fact]
    public async Task AnOlderBayDeletesInOneGo()
    {
        using var bay = Bay(Disk);
        bay.KnowsDeleteSteps = false;
        using var client = await ConnectAsync(bay);
        var seen = new List<BayDeleteProgress>();

        Assert.Null(await client.DeletePathAsync(Disk, true, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(seen.Add)));

        Assert.Empty(seen);
        Assert.Equal((0, 2), (Left(bay, Disk), Deletes(bay)));
    }

    // A Loadout Bay that knows the steps and refuses with -EINVAL isn't asked again without them.
    [Theory]
    [InlineData("0.12.0-dev.300", 1)]
    [InlineData("0.12.0-dev.299", 2)]
    public async Task OnlyALoadoutBayFromBeforeTheStepsIsAskedWithoutThem(string version, int asked)
    {
        using var bay = new FakeLoadoutBay(version: version) { PathDeleteStatus = _ => BayWire.StatusInvalid };
        bay.PathFolders.UnionWith(["hdd0:+MEDIA", Disk]);
        using var client = await ConnectAsync(bay);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.DeletePathAsync(Disk, true));

        Assert.Equal((BayWire.StatusInvalid, asked), (error.Status, Deletes(bay)));
    }

    // Each step is waited for as one step, not as the whole folder; a guard's refusal comes as ever.
    [Fact]
    public async Task AStepThatNeverAnswersIsGivenUpAfterItsOwnWait()
    {
        using var bay = Bay(Disk);
        var clock = bay.Clock = new FakeClock();
        bay.Takes = (command, _) => command == BayWire.CommandPathDelete ? TimeSpan.FromSeconds(31) : TimeSpan.Zero;
        using var client = await ConnectAsync(bay);
        client.Clock = clock;

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.DeletePathAsync(Disk, true, TimeSpan.FromHours(1)));

        Assert.True(error.TimedOut);
    }

    [Fact]
    public async Task ARefusalDeletesNothing()
    {
        using var bay = Bay(Disk);
        bay.Guard = (path, confirmed) => path == Disk && !confirmed ? (BayWire.StatusCancelled, "Asks first.") : (0, string.Empty);
        using var client = await ConnectAsync(bay);
        var seen = new List<BayDeleteProgress>();

        var refusal = await Assert.ThrowsAsync<BayGuardException>(() => client.DeletePathAsync(
            Disk, false, BayWaits.Reply, new SynchronousProgress<BayDeleteProgress>(seen.Add)));

        Assert.Equal("Asks first.", refusal.Reason);
        Assert.Empty(seen);
        Assert.Equal(7, Left(bay, Disk));
    }

    [Theory]
    [InlineData(19, 0)]
    [InlineData(20, 1)]
    [InlineData(20, 2)]
    public void AnAnswerInTheWrongFormIsRefused(int bytes, int fault)
    {
        var payload = new byte[bytes];
        if (fault == 1)
        {
            payload[0] = 1; // one gone of none
        }
        else if (fault == 2)
        {
            payload[16] = 2;
        }

        Assert.Throws<InvalidDataException>(() => BayWire.ReadPathDelete(payload));
    }
}
