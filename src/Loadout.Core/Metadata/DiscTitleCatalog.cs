using System.Net;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Metadata;

/// <summary>
/// <see cref="Failed"/> means the database could not be asked (offline or a server error), so
/// <see cref="Found"/> = false says nothing about the game. That answer is not cached.
/// </summary>
public sealed record DiscTitleLookup(string CanonicalDiscId, string? Title, bool Found, bool FromCache, bool Failed = false);

public interface IDiscTitleCatalog
{
    Task<DiscTitleLookup> LookupAsync(DiscId discId, CancellationToken cancellationToken);

    /// <summary>A person began something that needs titles: the website is asked again, whatever it did a moment ago.</summary>
    void AskAgain()
    {
    }
}

/// <summary>
/// Reads one CFG at a time. A cached title is returned without a network call.
/// The CFG text is parsed and discarded. Only the title is stored. After the website didn't answer in time, only
/// cached titles are given for a while (<see cref="WebsiteRest"/>), or until a person asks (<see cref="AskAgain"/>).
/// </summary>
public sealed class OplCfgTitleCatalog : IDiscTitleCatalog
{
    private readonly HttpClient _http;
    private readonly DiscTitleCache _cache;
    private readonly WebsiteRest _rest;

    public OplCfgTitleCatalog(HttpClient http, DiscTitleCache cache, TimeProvider? time = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _rest = new WebsiteRest(time ?? TimeProvider.System);
    }

    public void AskAgain() => _rest.End();

    public async Task<DiscTitleLookup> LookupAsync(DiscId discId, CancellationToken cancellationToken)
    {
        var cached = _cache.TryGet(discId.Canonical);
        if (cached is not null)
        {
            if (cached.Found && !string.IsNullOrWhiteSpace(cached.Title))
            {
                var cleaned = OplCfgDatabase.CleanTitle(cached.Title);
                if (!string.Equals(cleaned, cached.Title, StringComparison.Ordinal))
                {
                    _cache.Store(new DiscTitleEntry(discId.Canonical, cleaned, !string.IsNullOrWhiteSpace(cleaned)));
                    return new DiscTitleLookup(discId.Canonical, cleaned, !string.IsNullOrWhiteSpace(cleaned), true);
                }
            }

            return new DiscTitleLookup(discId.Canonical, cached.Title, cached.Found, true);
        }

        if (_rest.IsOn)
        {
            return new DiscTitleLookup(discId.Canonical, null, false, false, Failed: true);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(OplCfgDatabase.RecordUri(discId), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            if (ex is TaskCanceledException)
            {
                _rest.Begin();
            }

            return new DiscTitleLookup(discId.Canonical, null, false, false, Failed: true);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _cache.Store(new DiscTitleEntry(discId.Canonical, null, false));
                return new DiscTitleLookup(discId.Canonical, null, false, false);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new DiscTitleLookup(discId.Canonical, null, false, false, Failed: true);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var title = OplCfgDatabase.ParseTitle(body);
            if (string.IsNullOrWhiteSpace(title))
            {
                _cache.Store(new DiscTitleEntry(discId.Canonical, null, false));
                return new DiscTitleLookup(discId.Canonical, null, false, false);
            }

            _cache.Store(new DiscTitleEntry(discId.Canonical, title, true));
            return new DiscTitleLookup(discId.Canonical, title, true, false);
        }
    }
}
