using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The save list's icons and SAVE DETAILS' (CardsTabViewModel.Saves.cs): the background read's for the PS2's cards, read off
/// the UI thread here for this PC's (a drive's, PCSX2's, a whole-card backup's, Backups on this PC's), each card's read again
/// once the card is read again; and SAVE DETAILS' at 96 × 96, from the icon cache, which keeps it with the list's.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // The icons: each still as an image, the saves found to have none, the read of this PC's cards' icons under way, and the
    // read of each of this PC's cards its icons are of.
    private readonly Dictionary<(string CardKey, string Folder), ImageSource> _iconImages = [];
    private readonly HashSet<(string CardKey, string Folder)> _noIcons = [];
    private readonly Dictionary<string, object?> _iconsOf = new(StringComparer.Ordinal);
    private CancellationTokenSource? _iconStop;
    private Task _iconRead = Task.CompletedTask;
    private string? _iconCard;
    private object? _iconReadOf;

    // SAVE DETAILS' icons at 96 × 96 found, and asked for.
    private readonly Dictionary<(string CardKey, string Folder), ImageSource> _detailsIcons = [];
    private readonly HashSet<(string CardKey, string Folder)> _detailsAsked = [];

    // SAVE DETAILS' icon: the save's at 96 × 96 once found in the icon cache, which keeps it with the list's; meanwhile the
    // list's, made larger. It is looked for once the list's is there, as both are drawn together.
    private ImageSource? DetailsIcon(CardItem card, SaveListRow row)
    {
        if (!row.HasIcon)
        {
            return null;
        }

        var key = IconKey(card, row);
        if (_detailsIcons.TryGetValue(key, out var found))
        {
            return found;
        }

        var listIcon = _iconImages.GetValueOrDefault(key);
        if (listIcon is not null && _detailsAsked.Add(key) && CacheKeyOf(card, row) is { } cacheKey)
        {
            _ = ReadDetailsIconAsync(key, cacheKey, row);
        }

        return listIcon;
    }

    private async Task ReadDetailsIconAsync((string CardKey, string Folder) key, string cacheKey, SaveListRow row)
    {
        try
        {
            var cache = _services.Icons;
            var still = await Task.Run(() => row.Backup is { } save
                ? cache.Get(cacheKey, save.Folder, save.Newest.FileSize, save.Newest.Saved, SaveIcons.DetailsSize)
                : row.Row is { } saveRow ? SaveIcons.Kept(cacheKey, saveRow, SaveIcons.DetailsSize, cache) : null);
            if (still is not null && !_disposed)
            {
                _detailsIcons[key] = Image(still, SaveIcons.DetailsSize);
                ShowSavePane();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
    }

    // The key an icon cache keeps a save's stills under: a memory card's and OPL's card's as the background read keeps them,
    // this PC's cards' by their key in the list, a backup's by the card it came from; null for none.
    private string? CacheKeyOf(CardItem card, SaveListRow row) => card.Kind switch
    {
        CardItemKind.MemoryCard => Ps2CardReader.IconCacheKey(card.Key == CardList.SlotKey(1) ? 1 : 0),
        CardItemKind.OplOnHdd => _vmc is { } vmc && card.CardName is { } name ? Ps2CardReader.IconCacheKey(vmc, name) : null,
        CardItemKind.Backups => row.Backup is { } save ? BackupIconKey(save) : null,
        _ => card.Key,
    };

    // --- Icons ---

    // A row's icon in the tab's icons: the save's folder on its card, a backup's on the card it came from.
    private static (string CardKey, string Folder) IconKey(CardItem card, SaveListRow row) =>
        (row.Backup is { } save ? BackupIconKey(save) : card.Key, row.Folder);

    private static string BackupIconKey(BackedUpSave save) => CardList.BackupsKey + "|" + save.Source.Kind + "|" + save.Source.Key;

    // A row's icon as it is known: the still read, none, or the square until it is read.
    private void ShowIcon(CardItem card, SaveItem item)
    {
        // One with no icon of its own never shows another's under its key, as the second save of one folder name would the
        // first's (SaveRow.SharesName).
        if (!item.Row.HasIcon)
        {
            item.ShowIcon(null);
            return;
        }

        var key = IconKey(card, item.Row);
        if (_iconImages.TryGetValue(key, out var image))
        {
            item.ShowIcon(image);
        }
        else if (_icons.TryGetValue(key, out var still))
        {
            image = Image(still, CardContentsReader.IconSize);
            _iconImages[key] = image;
            item.ShowIcon(image);
        }
        else if (_noIcons.Contains(key))
        {
            item.ShowIcon(null);
        }
    }

    // A still found for a save (the background read's, or this PC's): the list's row shows it, and SAVE DETAILS looks for
    // its larger one again.
    private void IconRead((string CardKey, string Folder) key, byte[]? still)
    {
        _iconImages.Remove(key);
        _detailsIcons.Remove(key);
        _detailsAsked.Remove(key);
        if (still is null)
        {
            _noIcons.Add(key);
        }
        else
        {
            _icons[key] = still;
            _noIcons.Remove(key);
        }
    }

    // Another PS2's cards say nothing here: the icons of the PS2's memory cards and OPL's cards go.
    private void ForgetPs2Icons()
    {
        static bool OfThePs2(string cardKey) =>
            cardKey == CardList.SlotKey(0) || cardKey == CardList.SlotKey(1) || cardKey.StartsWith(CardList.OplKey(string.Empty), StringComparison.Ordinal);

        foreach (var key in _icons.Keys.Concat(_noIcons).Where(key => OfThePs2(key.CardKey)).ToList())
        {
            _icons.Remove(key);
            _noIcons.Remove(key);
            _iconImages.Remove(key);
            _detailsIcons.Remove(key);
            _detailsAsked.Remove(key);
        }
    }

    // This PC's card's icons go: those of a card read again, to be read again with it.
    private void ForgetIcons(CardItem card)
    {
        bool Of(string cardKey) => card.Kind == CardItemKind.Backups
            ? cardKey.StartsWith(CardList.BackupsKey + "|", StringComparison.Ordinal)
            : cardKey == card.Key;

        foreach (var key in _icons.Keys.Concat(_noIcons).Where(key => Of(key.CardKey)).ToList())
        {
            _icons.Remove(key);
            _noIcons.Remove(key);
            _iconImages.Remove(key);
            _detailsIcons.Remove(key);
            _detailsAsked.Remove(key);
        }
    }

    // The icons of this PC's cards the tab hasn't yet, read off the UI thread, one card at a time: kept ones from the icon
    // cache, the others drawn from the card's saves (one read of its file) or each backup's file, and kept. They are of the
    // card as read now: a card read again (F5, a drive plugged in again, a save changed in place) has its icons read again,
    // those that failed included (F3). Nothing is read of a drive being ejected (F4).
    private void ReadIcons(CardItem card, IReadOnlyList<SaveItem> items)
    {
        if (card.Kind is not (CardItemKind.OplOnDrive or CardItemKind.Pcsx2 or CardItemKind.WholeCard or CardItemKind.Backups)
            || (card.Kind == CardItemKind.OplOnDrive && _ejecting is { } ejecting && card.Key.StartsWith(CardList.DriveGroup(ejecting) + "|", StringComparison.Ordinal)))
        {
            return;
        }

        object? read = card.Kind == CardItemKind.Backups ? _backupSaves : card.Read;
        if (_iconsOf.TryGetValue(card.Key, out var was) && !ReferenceEquals(was, read))
        {
            ForgetIcons(card);
        }

        _iconsOf[card.Key] = read;
        var wanted = items.Select(item => item.Row).Where(row => row.HasIcon && !_icons.ContainsKey(IconKey(card, row)) && !_noIcons.Contains(IconKey(card, row))).ToList();
        if (wanted.Count == 0 || (string.Equals(_iconCard, card.Key, StringComparison.Ordinal) && ReferenceEquals(_iconReadOf, read) && !_iconRead.IsCompleted))
        {
            return;
        }

        _iconStop?.Cancel();
        var stop = new CancellationTokenSource();
        _iconStop = stop;
        _iconCard = card.Key;
        _iconReadOf = read;
        _iconRead = ReadIconsAsync(card, wanted, read, stop, _iconRead);
    }

    private async Task ReadIconsAsync(CardItem card, List<SaveListRow> rows, object? read, CancellationTokenSource stop, Task before)
    {
        try
        {
            // The read this one replaced was stopped, but may still be reading its card's file.
            await before.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            var cache = _services.Icons;
            var backups = _services.Backups;
            var source = card.Card;
            var cardKey = card.Key;
            var found = await Task.Run(() => IconsOfAsync(cardKey, source, rows, cache, backups, stop.Token), stop.Token);
            if (stop.IsCancellationRequested || _disposed || !ReferenceEquals(_iconsOf.GetValueOrDefault(cardKey), read))
            {
                return;
            }

            foreach (var (key, still) in found)
            {
                IconRead(key, still);
            }

            // A save the card's file no longer held shows no icon, and isn't asked for again until the card is read again.
            foreach (var key in rows.Select(row => IconKey(card, row)).Where(key => !found.Any(each => each.Key == key)))
            {
                _noIcons.Add(key);
            }

            ShowIcons();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Another card shown, its drive ejected, or closing Loadout.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or CardTakenOutException)
        {
            // The card's file went, or changed, or its drive was taken out (H7): its saves show without their icons until it is
            // read again.
            _services.Log.Add("Loadout couldn't read the icons of the saves on " + (card.Kind == CardItemKind.Backups ? CardTexts.BackupsOnThisPc : SentenceOf(card)) + ": " + ex.Message);
            if (ReferenceEquals(_iconsOf.GetValueOrDefault(card.Key), read))
            {
                foreach (var row in rows)
                {
                    _noIcons.Add(IconKey(card, row));
                }

                ShowIcons();
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            Unexpected(ex);
        }
        finally
        {
            if (ReferenceEquals(_iconStop, stop))
            {
                _iconStop = null;
            }

            stop.Dispose();
        }
    }

    // On the thread pool: each row's list icon, kept or drawn; null for a save without one.
    private static async Task<List<((string CardKey, string Folder) Key, byte[]? Still)>> IconsOfAsync(
        string cardKey, ICard? source, List<SaveListRow> rows, IconCache cache, SaveBackups backups, CancellationToken stop)
    {
        var found = new List<((string CardKey, string Folder) Key, byte[]? Still)>();
        var unread = new List<SaveRow>();
        foreach (var row in rows)
        {
            stop.ThrowIfCancellationRequested();
            if (row.Backup is { } save)
            {
                found.Add(((BackupIconKey(save), save.Folder), BackupIcon(save, cache, backups)));
            }
            else if (row.Row is { } saveRow && SaveIcons.Kept(cardKey, saveRow, CardContentsReader.IconSize, cache) is { } kept)
            {
                found.Add(((cardKey, saveRow.Folder), kept));
            }
            else if (row.Row is { } toRead)
            {
                unread.Add(toRead);
            }
        }

        if (unread.Count > 0 && source is not null)
        {
            await source.ReadSavesAsync(
                [.. unread.Select(row => row.Folder)],
                read =>
                {
                    var row = unread.First(save => save.Folder == read.Folder);
                    var still = read.Save is { } content && SaveIcons.ListIconIn(content) is { } icon && SaveIcons.ListIconOf(row) is { } file
                        ? SaveIcons.Draw(icon.File, icon.Sys, cardKey, row.Folder, file.Size, file.Modified, CardContentsReader.IconSize, cache)
                        : null;
                    found.Add(((cardKey, row.Folder), still));
                    return Task.CompletedTask;
                },
                stop).ConfigureAwait(false);
        }

        return found;
    }

    // A backup's list icon, kept by its file's size and the time its save was saved, else drawn from its file and kept.
    private static byte[]? BackupIcon(BackedUpSave save, IconCache cache, SaveBackups backups)
    {
        var key = BackupIconKey(save);
        if (cache.Get(key, save.Folder, save.Newest.FileSize, save.Newest.Saved, CardContentsReader.IconSize) is { } kept)
        {
            return kept;
        }

        try
        {
            return SaveIcons.ListIconIn(backups.Read(save.Newest)) is { } icon
                ? SaveIcons.Draw(icon.File, icon.Sys, key, save.Folder, save.Newest.FileSize, save.Newest.Saved, CardContentsReader.IconSize, cache)
                : null;
        }
        catch (InvalidDataException)
        {
            // Its file changed or went since: no icon.
            return null;
        }
    }

    // The icons of the card's rows, the ones the filter box hides too, as they are known now, those still to read read, and SAVE
    // DETAILS'.
    private void ShowIcons()
    {
        if (_selectedCard is { } card)
        {
            foreach (var item in _saveItems.Values)
            {
                ShowIcon(card, item);
            }

            ReadIcons(card, [.. _saveItems.Values]);
        }

        ShowSavePane();
    }

    // Stops the read of this PC's cards' icons, and waits for it to end: the drive is about to be ejected.
    private Task StopIconsAsync()
    {
        _iconStop?.Cancel();
        _iconStop = null;
        return _iconRead;
    }

    // A still, BGRA32 with its colour premultiplied, as an image any thread may show.
    private static BitmapSource Image(byte[] pixels, int size)
    {
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        image.Freeze();
        return image;
    }
}
