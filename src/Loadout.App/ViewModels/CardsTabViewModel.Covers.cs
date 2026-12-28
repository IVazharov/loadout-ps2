using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loadout.Core;

namespace Loadout.App;

/// <summary>
/// The save list's covers (CardsTabViewModel.Saves.cs): each game's, the one this PC has or fetched as the Artwork page
/// fetches it, one disc after the other, decoded off the UI thread and kept for the session.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // The covers by disc ID (null for none), the disc IDs asked for, and those left to fetch.
    private readonly Dictionary<string, ImageSource?> _covers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _coversAsked = new(StringComparer.Ordinal);
    private readonly Queue<DiscId> _coversLeft = new();
    private readonly CancellationTokenSource _coverStop = new();
    private bool _fetchingCovers;

    // Each row's cover, as far as it is known; the disc IDs not looked for yet are fetched, one after the other.
    private void WantCovers(IReadOnlyList<SaveItem> items)
    {
        foreach (var item in items)
        {
            if (item.Row.Disc is not { } disc)
            {
                item.ShowCover(null);
            }
            else if (_covers.TryGetValue(disc.Canonical, out var cover))
            {
                item.ShowCover(cover);
            }
            else if (_coversAsked.Add(disc.Canonical))
            {
                _coversLeft.Enqueue(disc);
            }
        }

        if (!_fetchingCovers && _coversLeft.Count > 0)
        {
            _ = FetchCoversAsync();
        }
    }

    /// <summary>
    /// A game's cover on this PC is another one now, a person's own, or with <paramref name="has"/> false gone: the saves listed show it so. One that
    /// is gone isn't looked for on the internet for them here, only as a list of saves is next shown.
    /// </summary>
    public void CoverChanged(DiscId disc, bool has)
    {
        _covers.Remove(disc.Canonical);
        _coversAsked.Remove(disc.Canonical);
        List<SaveItem> items = [.. _saveItems.Values.Where(item => item.Row.Disc?.Canonical == disc.Canonical)];
        if (has)
        {
            WantCovers(items);
            return;
        }

        foreach (var item in items)
        {
            item.ShowCover(null);
        }
    }

    // The covers left, each the cached one or fetched as the Artwork page fetches them, and decoded, off the UI thread (F14);
    // a cover that can't be had shows the plain card icon.
    private async Task FetchCoversAsync()
    {
        _fetchingCovers = true;
        try
        {
            while (_coversLeft.Count > 0 && !_disposed)
            {
                var disc = _coversLeft.Dequeue();
                ImageSource? cover;
                try
                {
                    cover = await Task.Run(async () => await _services.FetchCover(disc, _coverStop.Token).ConfigureAwait(false) is { } path ? Decoded(path) : null);
                }
                catch (OperationCanceledException) when (_coverStop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
                {
                    cover = null;
                }

                _covers[disc.Canonical] = cover;
                foreach (var item in _saveItems.Values.Where(item => item.Row.Disc?.Canonical == disc.Canonical))
                {
                    item.ShowCover(cover);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
        finally
        {
            _fetchingCovers = false;
        }
    }

    // A cover's file decoded at twice the cell's 48 px height, for a sharp picture on a screen scaled up; null for a file
    // that isn't a picture.
    private static BitmapImage? Decoded(string path)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path), writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 96;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
