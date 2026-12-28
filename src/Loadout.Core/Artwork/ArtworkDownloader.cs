using System.Net.Sockets;
using Loadout.Core;

namespace Loadout.Artwork;

/// <summary>
/// Fills the artwork cache from the provider. A file already in the cache is not
/// downloaded again. A failed or missing download is skipped; only files that
/// validate are stored. Nothing here contacts the PS2.
/// </summary>
public sealed class ArtworkDownloader
{
    // So many pictures in a row without an answer, and the website isn't asked on.
    private const int Enough = 2;

    private readonly IArtworkProvider _provider;
    private readonly ArtworkCache _cache;

    public ArtworkDownloader(IArtworkProvider provider, ArtworkCache cache)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    /// <summary>Downloads every missing kind for each disc and returns what is cached afterwards.</summary>
    public async Task<IReadOnlyList<CachedArtwork>> DownloadAsync(
        IReadOnlyList<DiscId> discs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discs);
        var ready = new List<CachedArtwork>();
        foreach (var discId in discs)
        {
            ready.AddRange(await CollectAsync(discId, cancellationToken).ConfigureAwait(false));
        }

        return ready;
    }

    /// <summary>
    /// A disc's cover for the Memory cards tab's save list: the cached cover, or its icon art when that alone is cached
    /// (<see cref="ArtworkCache.CoverOrIconPath"/>); else the cover alone downloaded and cached. Null when none is online or
    /// the download fails.
    /// </summary>
    public async Task<string?> CoverAsync(DiscId discId, CancellationToken cancellationToken = default)
    {
        if (_cache.CoverOrIconPath(discId.Canonical) is { } cached)
        {
            return cached;
        }

        ArtworkDownload? download;
        try
        {
            download = await _provider.DownloadAsync(discId, OplArtKind.Cover, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDownloadFailure(ex, cancellationToken))
        {
            return null;
        }

        return download is null ? null : _cache.Store(discId, OplArtKind.Cover, download.Content).Artwork?.FullPath;
    }

    public async Task<IReadOnlyList<CachedArtwork>> CollectAsync(DiscId discId, CancellationToken cancellationToken = default) =>
        (await LookAsync(discId, cancellationToken).ConfigureAwait(false)).Ready;

    /// <summary>
    /// Asks the website for each kind of a disc's artwork this PC hasn't, also one it said before that it hasn't, and keeps what it answered.
    /// One picture it gives no answer about is left for the next look; after two in a row, or one it didn't answer about in time, it isn't asked on.
    /// </summary>
    public Task<ArtworkLook> LookAsync(DiscId discId, CancellationToken cancellationToken = default) => LookAsync(discId, ask: true, cancellationToken);

    /// <summary>
    /// The same, or, without <paramref name="ask"/>, only what this PC has: for the games of a job after the one the website didn't answer about in time
    /// (<see cref="ArtworkLook.NotInTime"/>), as each would wait for it again.
    /// </summary>
    public async Task<ArtworkLook> LookAsync(DiscId discId, bool ask, CancellationToken cancellationToken)
    {
        var before = _cache.Of(discId);
        var (ready, none, unanswered) = (new List<CachedArtwork>(), new HashSet<OplArtKind>(before.NotOnline), new HashSet<OplArtKind>());
        var (found, inARow, notInTime, notKept, asked) = (0, ask ? 0 : Enough, false, false, false);
        try
        {
            foreach (var kind in OplArtCatalog.Kinds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_cache.TryGet(discId, kind) is { } existing)
                {
                    ready.Add(existing);
                    continue;
                }

                if (inARow >= Enough || notKept)
                {
                    unanswered.Add(kind);
                    continue;
                }

                ArtworkDownload? download;
                try
                {
                    download = await _provider.DownloadAsync(discId, kind, cancellationToken).ConfigureAwait(false);
                    inARow = 0;
                }
                catch (Exception ex) when (IsDownloadFailure(ex, cancellationToken))
                {
                    notInTime = ex is OperationCanceledException;
                    inARow = notInTime ? Enough : inARow + 1;
                    unanswered.Add(kind);
                    continue;
                }

                try
                {
                    // One that isn't a picture OPL shows is as good as none.
                    asked = true;
                    if (download is not null && _cache.Store(discId, kind, download.Content).Artwork is { } artwork)
                    {
                        found++;
                        ready.Add(artwork);
                        none.Remove(kind);
                    }
                    else
                    {
                        none.Add(kind);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // No room for it on this PC, or its folder can't be written to: the game goes without this file.
                    notKept = true;
                    unanswered.Add(kind);
                }
            }
        }
        finally
        {
            // Also of a look that was cancelled: what was answered is known.
            if (asked)
            {
                _cache.KeepNotOnline(discId, none, DateOnly.FromDateTime(DateTime.Now));
            }
        }

        return new ArtworkLook(ready, found, unanswered.Count == 0, inARow >= Enough, notKept) { NotInTime = notInTime };
    }

    private static bool IsDownloadFailure(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        return exception is HttpRequestException or IOException or SocketException or TaskCanceledException;
    }
}
