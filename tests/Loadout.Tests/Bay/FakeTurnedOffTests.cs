using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Loadout.Fakes;

namespace Loadout.Bay;

/// <summary>The fake PS2 as the tests switch it off.</summary>
public sealed class FakeTurnedOffTests
{
    // One left open was answered by nobody: the automatic backup that had just connected waited half a minute for it, and Connect behind the backup.
    [Fact]
    public async Task AConnectionMadeAsItGoesOffEndsAtOnce()
    {
        var ends = new ConcurrentBag<SocketError?>();
        var clients = new List<Task>();
        for (var i = 0; i < 300; i++)
        {
            using var bay = new FakeLoadoutBay();
            var port = bay.Port;
            var begins = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            clients.Add(Task.Factory.StartNew(() => ends.Add(EndOf(port, begins)), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            await begins.Task;
            Thread.SpinWait(i * 40);
        }

        await Task.WhenAll(clients);
        Assert.All(ends, end => Assert.Contains(end, new SocketError?[] { SocketError.ConnectionRefused, SocketError.ConnectionReset }));
    }

    // How a connection ends for who made it; null where it was closed without a word, as one that was dropped is once .NET clears up.
    private static SocketError? EndOf(int port, TaskCompletionSource begins)
    {
        using var client = new TcpClient { ReceiveTimeout = 10_000 };
        begins.SetResult();
        try
        {
            client.Connect(IPAddress.Loopback, port);
            _ = client.GetStream().Read(new byte[1]);
            return null;
        }
        catch (SocketException ex)
        {
            return ex.SocketErrorCode;
        }
        catch (IOException ex) when (ex.InnerException is SocketException inner)
        {
            return inner.SocketErrorCode;
        }
    }
}
