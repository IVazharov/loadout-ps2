using System.Net.Sockets;
using System.Runtime.InteropServices;
using Loadout.Cards;
using Loadout.Images;

namespace Loadout.Bay;

/// <summary>
/// A connection whose exchange didn't end whole is lost for good, as the next command would take the answer still to come for
/// its own; and one to a PS2 that is off is found out by TCP's keep-alive.
/// </summary>
public sealed class BayOutOfStepTests
{
    private const string Stick = "mass0:/BIG.ISO";

    private const string Next = "mass0:/NEXT.BIN";

    private const string Lost = "The connection to Loadout Bay was lost.";

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private static readonly BayInstallRequest Game = new("SLUS-20043", "SLUS_200.43", "One", 10, 0, HdlDiscTypes.Ps2Cd);

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion) { Clock = new FakeClock() };
        bay.PathFolders.UnionWith(["mass0:", "hdd0:+OPL"]);
        return bay;
    }

    private static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay)
    {
        var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        client.Clock = bay.Clock ?? TimeProvider.System;
        return client;
    }

    // The command's answer comes, well after the client gave it up.
    private static void AnswersLate(FakeLoadoutBay bay, uint late, TimeSpan after) => bay.BeforePathRequest = (command, _) =>
    {
        if (command == late)
        {
            bay.Clock!.Advance(after);
            Thread.Sleep(200);
        }
    };

    private static async Task AssertLostAsync(Func<Task> call)
    {
        var error = await Assert.ThrowsAsync<LoadoutBayException>(call);
        Assert.Equal((Lost, 0, false), (error.Message, error.Status, error.TimedOut));
        Assert.True(Ps2CardReader.Lost(error));
    }

    // Windows may tell a read that is stopped just as it begins by its own error 995 and not as a cancel, on a busy PC 16 times in 60,000: Cancel
    // was then told as a lost connection.
    [Fact(Timeout = 30_000)]
    public async Task ACancelWindowsTellsAsAnErrorIsACancel()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        using var asked = new ManualResetEventSlim();
        using var answers = new ManualResetEventSlim();
        bay.BeforePathRequest = (_, _) =>
        {
            asked.Set();
            answers.Wait(TimeSpan.FromSeconds(20));
        };
        using var cancel = new CancellationTokenSource();
        var list = client.ListPathAsync("mass0:/", cancel.Token);
        Assert.True(asked.Wait(TimeSpan.FromSeconds(20)));

        // Whoever asked last to be told of a cancel is told first: the read ends by the error before it hears of the cancel.
        using var first = cancel.Token.Register(() => SpinWait.SpinUntil(() => CancelIoEx(client.Socket.SafeHandle, 0) & list.IsCompleted, TimeSpan.FromSeconds(20)));
        await cancel.CancelAsync();
        answers.Set();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list);
        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.Equal(SocketError.OperationAborted, Assert.IsType<SocketException>(error.InnerException?.InnerException).SocketErrorCode);
        await AssertLostAsync(() => client.ListPathAsync("mass0:/"));
    }

    // The same as it connects: nobody listens at the port, which Windows says after it tried again.
    [Fact(Timeout = 30_000)]
    public async Task ACancelOfAConnectThatFailsMeanwhileIsACancel()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var cancel = new CancellationTokenSource();
        var connect = LoadoutBayClient.ConnectAsync("127.0.0.1", port, cancel.Token);
        using var first = cancel.Token.Register(() => SpinWait.SpinUntil(() => connect.IsCompleted, TimeSpan.FromSeconds(20)));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);
    }

    // The .part's delete is answered after the time-out, which nobody hears of, and the answers to the next
    // file's chunks and to its commit, refused for no room, were then each taken for the one before.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterAPartsDeleteAnsweredTooLateNoFileIsSaidToBeWritten(bool cancelled)
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        AnswersLate(bay, BayWire.CommandPathDelete, TimeSpan.FromSeconds(31));
        using var cancel = new CancellationTokenSource();
        var progress = new Told(_ =>
        {
            if (cancelled)
            {
                cancel.Cancel();
            }
        });
        Task Send() => client.WritePathFromAsync(
            Stick, new MemoryStream(new byte[cancelled ? 100_000 : 99_999]), 100_000, 0, true, progress, null, cancel.Token);

        // The first error is the caller's own, not the delete's.
        if (cancelled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Send);
        }
        else
        {
            await Assert.ThrowsAsync<BaySourceException>(Send);
        }

        await AssertLostAsync(() => client.WritePathFromAsync(Next, new MemoryStream(new byte[100_000]), 100_000, 0, true, null, null, CancellationToken.None));
        Assert.DoesNotContain(bay.PathRequests, request => request.Path == Next);
    }

    // A big .part's delete on the stick takes long, its clusters being freed a sector of the FAT at a time.
    [Fact(Timeout = 30_000)]
    public async Task APartsDeleteOnTheStickIsWaitedForByItsSize()
    {
        using var bay = Bay();
        bay.Takes = (command, _) => command == BayWire.CommandPathDelete ? TimeSpan.FromSeconds(30.004) : TimeSpan.Zero;
        using var client = await ConnectAsync(bay);

        await Assert.ThrowsAsync<BaySourceException>(
            () => client.WritePathFromAsync(Stick, new MemoryStream(new byte[99_999]), 100_000, 0, true, null, null, CancellationToken.None));

        Assert.Empty(bay.PathFiles);
        await client.WritePathFromAsync(Next, new MemoryStream([1]), 1, 0, true, null, null, CancellationToken.None);
        Assert.Equal([1], bay.PathFiles[Next]);
    }

    [Fact]
    public void ABigFilesDeleteWaitsLongOnTheStickAlone()
    {
        Assert.Equal(TimeSpan.FromSeconds(30 + 400), BayWaits.DeleteFile(Stick, 4_000_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.DeleteFile("hdd0:+OPL/X", 4_000_000_000));
        Assert.Equal(TimeSpan.FromSeconds(30), BayWaits.DeleteFile("mc0:/X", 4_000_000));
    }

    [Fact(Timeout = 30_000)]
    public async Task ATimeOutIsTheConnectionsEnd()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        AnswersLate(bay, BayWire.CommandPathList, TimeSpan.FromSeconds(31));

        Assert.True((await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("mass0:/"))).TimedOut);

        await AssertLostAsync(() => client.GetConsoleInfoAsync());
        await AssertLostAsync(() => client.GetFreeSpaceAsync());
        Assert.DoesNotContain(BayWire.CommandConsoleInfo, bay.Commands);
    }

    [Fact(Timeout = 30_000)]
    public async Task ACancelInTheMiddleOfAnExchangeIsItsEndAndOneBeforeItIsNot()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListPathAsync("mass0:/", new CancellationToken(true)));
        Assert.Empty(await client.ListPathAsync("mass0:/"));

        using var cancel = new CancellationTokenSource();
        bay.BeforePathRequest = (_, _) =>
        {
            cancel.Cancel();
            Thread.Sleep(200);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListPathAsync("mass0:/", cancel.Token));

        await AssertLostAsync(() => client.ListPathAsync("mass0:/"));
    }

    // Not taken for an answer in a form Loadout doesn't know, after which a reader goes on.
    [Fact]
    public async Task ABrokenReplyIsTheConnectionsEnd()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        bay.ReplyMagic = 0x12345678;

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetConsoleInfoAsync());
        Assert.Equal("The reply did not come from Loadout Bay.", error.Message);
        Assert.True(Ps2CardReader.Lost(error));

        bay.ReplyMagic = BayWire.Magic;
        await AssertLostAsync(() => client.GetConsoleInfoAsync());
    }

    // What Loadout Bay refuses, and an answer that reads wrong but came whole, leave the connection as it was.
    [Fact]
    public async Task ARefusalLeavesTheConnectionInStep()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        bay.PlaceSpacePayload = [1, 2, 3];
        bay.PlaceSpaces["mass0:/"] = new BayPlaceSpace(1000, 500, 512, true, 1);

        await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPathAsync("mass0:/GONE"));
        await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetPlaceSpaceAsync("mass0:/"));

        Assert.Empty(await client.ListPathAsync("mass0:/"));
    }

    // Whoever goes on after a failure is told: the second game's delete isn't sent, and never called done by an answer to the
    // first.
    [Fact]
    public async Task AGamesDeleteWithABrokenAnswerEndsTheOthers()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games:
        [
            ("PP.SLUS-20675.HDL.One", BayGameTests.Synthetic("One", "SLUS_206.75")),
            ("PP.SLUS-20043.HDL.Two", BayGameTests.Synthetic("Two", "SLUS_200.43")),
        ]);
        var rows = (await BayLibrary.ReadAsync("127.0.0.1", bay.Port)).Games;
        var deletes = 0;
        bay.BeforeCommand = command => bay.ReplyMagic = command == BayWire.CommandDeleteGame && ++deletes == 1 ? 1 : BayWire.Magic;

        var removal = await BayGameChanges.RemoveAsync(bay.Listed, "127.0.0.1", rows, bay.Port);

        Assert.Empty(removal.Removed);
        Assert.Equal(["The reply did not come from Loadout Bay.", Lost], removal.Failed.Select(failure => failure.Reason));
        Assert.Equal("PP.SLUS-20043.HDL.Two", Assert.Single(bay.Games).Partition);
    }

    // The install is ended with INSTALL_END, not left half begun with its answer to come.
    [Fact(Timeout = 30_000)]
    public async Task AnInstallCancelledAsItBeginsIsTakenAwayAndTheConnectionStaysInStep()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandInstallBegin)
            {
                cancel.Cancel();
                Thread.Sleep(200);
            }
        };

        var error = await Assert.ThrowsAsync<BayInstallCancelledException>(
            () => client.InstallAsync(Game, new MemoryStream(new byte[Game.TotalBytes]), dataPort: bay.DataPort, cancellationToken: cancel.Token));

        Assert.True(error.PartialCopyRemoved);
        Assert.Contains(BayWire.CommandInstallEnd, bay.Commands);
        Assert.Empty(await client.ListGamesAsync());
    }

    // Only the options can be seen here: over loopback no PS2 goes off without closing its connection.
    [Fact]
    public async Task TheConnectionAsksWhetherThePs2IsStillThere()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        int Option(SocketOptionLevel level, SocketOptionName name) => (int)client.Socket.GetSocketOption(level, name)!;

        Assert.NotEqual(0, Option(SocketOptionLevel.Socket, SocketOptionName.KeepAlive));
        Assert.Equal(10, Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime));
        Assert.Equal(5, Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval));
        Assert.Equal(7, Option(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount));
        Assert.Equal(TimeSpan.FromSeconds(45), BayWaits.FirstProbe + (BayWaits.Probes * BayWaits.ProbeInterval));
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeHandle file, nint overlapped);

    private sealed class Told(Action<long> tell) : IProgress<long>
    {
        public void Report(long value) => tell(value);
    }
}
