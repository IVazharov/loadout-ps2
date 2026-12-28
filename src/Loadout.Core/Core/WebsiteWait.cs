namespace Loadout.Core;

/// <summary>
/// How long Loadout waits for a website, one rule for all it reads and downloads there: a site that doesn't begin its answer within
/// <see cref="ForAnswer"/> of being asked, or sends nothing more of it for <see cref="ForMore"/>, didn't answer in time. An answer that goes on
/// coming takes as long as it needs. Who asked gets the <see cref="TaskCanceledException"/> with a <see cref="TimeoutException"/> in it that an
/// <see cref="HttpClient"/> gives for its own time limit, which is over once an answer has begun; a cancel of theirs stays a cancel.
/// </summary>
public sealed class WebsiteWait : DelegatingHandler
{
    private readonly TimeSpan _forAnswer;
    private readonly TimeSpan _forMore;
    private readonly TimeProvider _time;

    private WebsiteWait(HttpMessageHandler network, TimeSpan forAnswer, TimeSpan forMore, TimeProvider time)
        : base(network) => (_forAnswer, _forMore, _time) = (forAnswer, forMore, time);

    public static TimeSpan ForAnswer { get; } = TimeSpan.FromSeconds(20);

    public static TimeSpan ForMore { get; } = TimeSpan.FromSeconds(30);

    /// <summary>The client for everything Loadout reads on the web; the tests give it their own network, and shorter waits or their own clock.</summary>
    public static HttpClient Client(HttpMessageHandler? network = null, TimeSpan? forAnswer = null, TimeSpan? forMore = null, TimeProvider? time = null) =>
        new(new WebsiteWait(network ?? new HttpClientHandler(), forAnswer ?? ForAnswer, forMore ?? ForMore, time ?? TimeProvider.System))
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await InTimeAsync(token => new ValueTask<HttpResponseMessage>(base.SendAsync(request, token)), _forAnswer, _time, cancellationToken).ConfigureAwait(false);
        var body = new StreamContent(new Body(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), _forMore, _time));
        foreach (var header in response.Content.Headers)
        {
            body.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = body;
        return response;
    }

    // Something of the site's, or that it didn't come in time; whoever cancels gets their own cancel.
    private static async ValueTask<T> InTimeAsync<T>(
        Func<CancellationToken, ValueTask<T>> asks, TimeSpan limit, TimeProvider time, CancellationToken cancellationToken)
    {
        using var late = new CancellationTokenSource(limit, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, late.Token);
        try
        {
            return await asks(over.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (late.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            const string NotInTime = "The website didn't answer in time.";
            throw new TaskCanceledException(NotInTime, new TimeoutException(NotInTime, ex));
        }
    }

    // The site's answer as it comes, each piece of it waited for only so long.
    private sealed class Body(Stream answer, TimeSpan forMore, TimeProvider time) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            InTimeAsync(token => answer.ReadAsync(buffer, token), forMore, time, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                answer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
