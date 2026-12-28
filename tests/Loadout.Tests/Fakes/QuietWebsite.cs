using System.Net;
using System.Net.Sockets;
using System.Text;
using Loadout.Core;

namespace Loadout.Fakes;

/// <summary>What a <see cref="QuietWebsite"/> does once it was asked.</summary>
public enum WebsiteDoes
{
    /// <summary>It took the connection and says nothing, as redump.org did on 27 December 2026.</summary>
    Nothing,

    /// <summary>It begins its answer and sends nothing more after half of it.</summary>
    Half,

    /// <summary>It sends its answer in small pieces, for longer in all than anybody waits for the next one.</summary>
    Slowly,

    /// <summary>It begins its answer, and sends the rest of it once the test lets it go on (<see cref="QuietWebsite.LetGo"/>).</summary>
    Held,

    /// <summary>It answers as a website should.</summary>
    All,
}

/// <summary>A website on this PC alone, for whatever address is asked, that keeps those who ask waiting.</summary>
public sealed class QuietWebsite : IDisposable
{
    // 15 of them, 0.4 s one after another: 5.6 s in all.
    private const int Pieces = 15;
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(0.4);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _closed = new();
    private readonly TaskCompletionSource _goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<HttpClient> _clients = [];
    private int _asked;
    private int _silentTo;

    public QuietWebsite(WebsiteDoes does, byte[]? body = null)
    {
        Does = does;
        Body = body ?? new byte[3000];
        _listener.Start();
        _ = TakeAsync();
    }

    public WebsiteDoes Does { get; set; }

    public byte[] Body { get; set; }

    /// <summary>How often it was asked for something.</summary>
    public int Asked => Volatile.Read(ref _asked);

    /// <summary>While true, nobody's wait for this silent site ends: a test looks at what is shown meanwhile.</summary>
    public bool KeepsWaiting { get; set; }

    /// <summary>
    /// Loadout's own client, whose whole web is this site. Its waits go by what the site does, not by the PC's clock, so that a test goes the same way on a
    /// PC of any speed: a wait is over a moment after the site has sent all it will send of its answer to it, and never while more is to come.
    /// </summary>
    public HttpClient Client() => Kept(WebsiteWait.Client(new Here(_listener.LocalEndpoint), time: new SitesClock(this)));

    /// <summary>The same with waits of its own, in seconds, by the PC's clock.</summary>
    public HttpClient Client(double forAnswer, double forMore) =>
        Kept(WebsiteWait.Client(new Here(_listener.LocalEndpoint), TimeSpan.FromSeconds(forAnswer), TimeSpan.FromSeconds(forMore)));

    /// <summary>Sends the rest of an answer that is <see cref="WebsiteDoes.Held"/>, and all of later ones.</summary>
    public void LetGo() => _goesOn.TrySetResult();

    public void Dispose()
    {
        _closed.Cancel();
        _listener.Stop();
        _clients.ForEach(client => client.Dispose());
        _closed.Dispose();
    }

    private HttpClient Kept(HttpClient client)
    {
        _clients.Add(client);
        return client;
    }

    private async Task TakeAsync()
    {
        try
        {
            while (true)
            {
                _ = AnswerAsync(await _listener.AcceptTcpClientAsync(_closed.Token).ConfigureAwait(false), _closed.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task AnswerAsync(TcpClient client, CancellationToken closed)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = new byte[8192];
                for (var read = 0; !Encoding.ASCII.GetString(request, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal);)
                {
                    var more = await stream.ReadAsync(request.AsMemory(read), closed).ConfigureAwait(false);
                    if (more == 0)
                    {
                        return;
                    }

                    read += more;
                }

                var number = Interlocked.Increment(ref _asked);
                var (does, body) = (Does, Body);
                if (does != WebsiteDoes.Nothing)
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n"), closed).ConfigureAwait(false);
                    var piece = does switch
                    {
                        WebsiteDoes.Half or WebsiteDoes.Held => (body.Length + 1) / 2,
                        WebsiteDoes.Slowly => (body.Length / Pieces) + 1,
                        _ => body.Length,
                    };
                    for (var sent = 0; sent < body.Length; sent += piece)
                    {
                        await stream.WriteAsync(body.AsMemory(sent, Math.Min(piece, body.Length - sent)), closed).ConfigureAwait(false);
                        if (does == WebsiteDoes.Half)
                        {
                            break;
                        }

                        await (does == WebsiteDoes.Slowly ? Task.Delay(Between, closed) : does == WebsiteDoes.Held ? _goesOn.Task.WaitAsync(closed) : Task.CompletedTask).ConfigureAwait(false);
                    }
                }

                if (does is WebsiteDoes.Nothing or WebsiteDoes.Half)
                {
                    Volatile.Write(ref _silentTo, number);
                    await Task.Delay(Timeout.Infinite, closed).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Whoever asked has gone, or the site has.
        }
    }

    // The time of those who wait for this site. The wait for an answer begins before the site is asked, so it is for the next one it gives; the wait for more
    // of one is for the last it was asked for. The tests ask one thing after another.
    private sealed class SitesClock(QuietWebsite site) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.True(dueTime == WebsiteWait.ForAnswer || dueTime == WebsiteWait.ForMore, "Nobody waits for a website for " + dueTime + ".");
            var wait = new Wait();
            _ = wait.EndsAsync(site, site.Asked + (dueTime == WebsiteWait.ForAnswer ? 1 : 0), () => callback(state));
            return wait;
        }
    }

    private sealed class Wait : ITimer
    {
        private volatile bool _gone;

        public async Task EndsAsync(QuietWebsite site, int asked, Action over)
        {
            do
            {
                await Task.Delay(20).ConfigureAwait(false);
            }
            while (!_gone && (site.KeepsWaiting || Volatile.Read(ref site._silentTo) < asked));

            if (!_gone)
            {
                over();
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => _gone = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // Every address leads to this site.
    private sealed class Here(EndPoint at) : DelegatingHandler(new SocketsHttpHandler { UseProxy = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri("http://" + at + request.RequestUri!.AbsolutePath);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
