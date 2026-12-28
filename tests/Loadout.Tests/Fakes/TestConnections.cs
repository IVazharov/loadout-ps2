using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Loadout.Bay;

namespace Loadout.Fakes;

/// <summary>
/// How the tests' own servers end a connection. Windows keeps the port of whoever ends one first for two minutes (TIME_WAIT), and thousands of
/// tests that each connect to a fake PS2 used up all of its 16,384. A reset by the other side, once the first has left, gives the port back at
/// once, and nobody sees it: Loadout has closed its end by then.
/// </summary>
internal static class TestConnections
{
    /// <summary>Ends <paramref name="client"/> with a reset. Only for one whose other side has left, or nobody looks at any more.</summary>
    public static void LeaveNothing(TcpClient client)
    {
        try
        {
            // The socket itself: disposing the TcpClient first says an ordinary end, and then the reset comes too late.
            var socket = client.Client;
            socket.LingerState = new LingerOption(true, 0);
            socket.Dispose();
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Reset by the other side already.
        }
    }

    /// <summary>
    /// A connection to a fake PS2, asked for up to three times where Windows didn't say in Loadout's 5 seconds that it is there, as on a very busy PC.
    /// Only that: a fake that then doesn't answer, or refuses, ends the test as ever, and so does a third connect that isn't answered.
    /// </summary>
    public static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay, CancellationToken cancellationToken = default)
    {
        for (var asked = 1; ; asked++)
        {
            try
            {
                return await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port, cancellationToken);
            }
            catch (LoadoutBayException ex) when (asked < 3 && ex is { Unreachable: true, Technical: { } why } && why.Contains("it did not answer within 5 seconds", StringComparison.Ordinal))
            {
            }
        }
    }

    /// <summary>Waits until the other side, which has nothing more to send, leaves; one that stays a while longer sees an ordinary end.</summary>
    public static async Task WhenLeftAsync(TcpClient client)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            if (await client.GetStream().ReadAsync(new byte[1], limit.Token) == 0)
            {
                LeaveNothing(client);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // Reset by the other side already, or still there.
        }
    }

    /// <summary>
    /// Loadout gives a connect 5 seconds. Windows answers one on this PC by itself, but on a busy PC the thread that hears of it could come later:
    /// the pool adds one or two threads a second once its first are taken, as by a test that waits for a fake to stop. So it has enough from the start.
    /// </summary>
    [ModuleInitializer]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "The tests are no library.")]
    internal static void EnoughThreads()
    {
        ThreadPool.GetMinThreads(out var workers, out var ports);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), Math.Max(ports, 64));
    }
}
