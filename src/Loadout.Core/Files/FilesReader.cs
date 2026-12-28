using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// Reads the PS2's places and folders for the Files tab, changing nothing. What Loadout Bay refuses for one place is that
/// place's; only a lost connection, an answer that doesn't come, or a Loadout Bay too old fails a read.
/// </summary>
public static class FilesReader
{
    /// <summary>
    /// The PS2's places: <see cref="ReadListAsync"/>, then <see cref="ReadRoomsAsync"/>, on one connection. <paramref name="progress"/>
    /// gets the read so far after each step.
    /// </summary>
    public static async Task<PlacesRead> ReadPlacesAsync(
        LoadoutBayClient bay, SetupSnapshot setup, IProgress<PlacesRead>? progress, CancellationToken cancellationToken)
    {
        var read = await ReadListAsync(bay, setup, progress, cancellationToken).ConfigureAwait(false);
        return await ReadRoomsAsync(bay, setup, read, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The quick part, which says what places there are: the hard disk's partitions with the free room beside them, and what is in the
    /// memory card slots; and while OPL's setting is lost, which partitions have a folder of OPL's.
    /// </summary>
    public static async Task<PlacesRead> ReadListAsync(
        LoadoutBayClient bay, SetupSnapshot setup, IProgress<PlacesRead>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(setup);
        var read = await ReadDiskAsync(
            bay, new PlacesRead(setup.Host, setup.Info.ConsoleKey, null, null, null, setup.Stick, new Dictionary<string, BayPlaceSpace>(), DateTimeOffset.UtcNow),
            cancellationToken).ConfigureAwait(false);
        if (OplLost.Is(setup))
        {
            read = read with { WithOplFolders = await WithOplFoldersAsync(bay, read, cancellationToken).ConfigureAwait(false) };
        }

        progress?.Report(read);
        var (cards, _) = await AskAsync(() => bay.GetCardInfoAsync(cancellationToken)).ConfigureAwait(false);
        read = read with { Cards = cards };
        progress?.Report(read);
        return read;
    }

    /// <summary>
    /// What <paramref name="read"/> still lacks: the room of each partition Loadout may change (each mounted in turn, so no other is
    /// asked), of each memory card and, last, of the USB stick, whose room may take a minute to count; and again that of
    /// <see cref="PlacesRead.Stale"/>, the card slots looked at first where one of them is. A read stopped part-way goes on from the last
    /// one <paramref name="progress"/> got, so whoever asks for Loadout Bay meanwhile needn't wait for it. A partition list that couldn't be read is never looked at
    /// here (<see cref="PlacesRead.ListUnread"/>): that is <see cref="LookAtListAsync"/>, once a person asks.
    /// </summary>
    public static async Task<PlacesRead> ReadRoomsAsync(
        LoadoutBayClient bay, SetupSnapshot setup, PlacesRead read, IProgress<PlacesRead>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(read);

        PlacesRead Told(PlacesRead next)
        {
            progress?.Report(next);
            return next;
        }

        if (read.Stale.Contains(Place.Card(0).Root) || read.Stale.Contains(Place.Card(1).Root))
        {
            var (now, _) = await AskAsync(() => bay.GetCardInfoAsync(cancellationToken)).ConfigureAwait(false);
            read = Told(read with { Cards = now ?? read.Cards });
        }

        var places = Changeable(read);
        for (var slot = 0; slot < 2; slot++)
        {
            // Without CARD_INFO's answer, the setup's own look at the slot tells.
            if (read.Cards is { } cards ? cards[slot].Kind == BayCardKind.Ps2 : slot == 0 ? setup.Card1 : setup.Card2)
            {
                places.Add(Place.Card(slot));
            }
        }

        foreach (var place in places.Append(Place.Stick).Where(place => !read.HasRoom(place)).ToList())
        {
            var (space, failure) = await AskAsync(() => bay.GetPlaceSpaceAsync(place.Root, cancellationToken)).ConfigureAwait(false);
            if (place.Kind == PlaceKind.Stick)
            {
                read = read with { StickIn = failure?.Status != BayWire.StatusNoDevice };
            }

            read = Told(read.WithRoom(place, space, unread: place.Kind != PlaceKind.Stick || read.StickIn));
        }

        // A slot emptied meanwhile has no room to read again.
        return read.Stale.Count == 0 ? read : read with { Stale = new HashSet<string>() };
    }

    /// <summary>
    /// What is wrong with the hard disk's list where reading it failed (<see cref="PlacesRead.ListUnread"/>), changing nothing. Only for a
    /// person who asked: it reads the whole list, which may take minutes, and Loadout Bay finishes it and answers nobody else until then,
    /// also when the connection closes. So its caller keeps Loadout Bay's turn until it ends, whatever is cancelled meanwhile.
    /// </summary>
    public static Task<BayPartitionCheck> LookAtListAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        return bay.CheckPartitionsAsync(cancellationToken);
    }

    /// <summary>
    /// The folder at <paramref name="inner"/> of a place (<see cref="Place.PathOf"/>), or the nearest one above it that is there
    /// when it is gone, or is a file now (<see cref="FolderRead.Moved"/>). When another stick is put in while it is read, the
    /// folder is read again from its start once (<see cref="FolderRead.Swapped"/>), never two sticks' entries together; again,
    /// it throws <see cref="BayStickSwappedException"/>. A listing that fails part-way throws, never a shorter folder.
    /// </summary>
    public static async Task<FolderRead> ReadFolderAsync(LoadoutBayClient bay, Place place, string inner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(inner);
        try
        {
            return await ReadNearestAsync(bay, place, inner, cancellationToken).ConfigureAwait(false);
        }
        catch (BayStickSwappedException)
        {
            return await ReadNearestAsync(bay, place, inner, cancellationToken).ConfigureAwait(false) with { Swapped = true };
        }
    }

    private static async Task<FolderRead> ReadNearestAsync(LoadoutBayClient bay, Place place, string inner, CancellationToken cancellationToken)
    {
        for (var at = inner; ; at = at[..Math.Max(at.LastIndexOf('/'), 0)])
        {
            try
            {
                var browse = await bay.BrowseAsync(place.PathOf(at), cancellationToken).ConfigureAwait(false);
                return new FolderRead(place, at, browse, PlaceMark.Of(browse.Stick)) { Moved = at.Length != inner.Length };
            }
            catch (LoadoutBayException ex) when (at.Length > 0 && ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
            {
                // Gone, or a file has its name now: the folder it was in.
            }
        }
    }

    // A partition whose name no path carries can't be asked of: its row says so.
    private static List<Place> Changeable(PlacesRead read) =>
        [.. (read.Disk?.Partitions ?? []).Where(partition => partition.MayChange).Select(Place.OfPartition).OfType<Place>().Where(place => BayWire.IsPath(place.Root))];

    // One that doesn't open, or can't be listed, has none that anybody could see.
    private static async Task<IReadOnlySet<string>> WithOplFoldersAsync(LoadoutBayClient bay, PlacesRead read, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>();
        foreach (var place in Changeable(read))
        {
            var (top, _) = await AskAsync(() => bay.BrowseAsync(place.Root, cancellationToken)).ConfigureAwait(false);
            if (top?.Entries.Any(OplLost.IsOpls) == true)
            {
                found.Add(place.Root);
            }
        }

        return found;
    }

    // The partitions, and the room beside them; neither without a hard disk.
    private static async Task<PlacesRead> ReadDiskAsync(LoadoutBayClient bay, PlacesRead read, CancellationToken cancellationToken)
    {
        var (disk, failure) = await AskAsync(() => bay.ListPartitionsAsync(cancellationToken)).ConfigureAwait(false);
        if (disk is null)
        {
            return failure!.Status == BayWire.StatusNoDevice ? read : read with { DiskError = failure.Message, ListUnread = failure.Status == BayWire.StatusIo };
        }

        var (room, _) = await AskAsync(() => bay.GetFreeSpaceAsync(cancellationToken)).ConfigureAwait(false);
        return read with { Disk = disk, DiskFree = room is null ? null : (long)room.FreeBytes };
    }

    // An answer, or Loadout Bay's refusal of this one thing.
    private static async Task<(T? Answer, LoadoutBayException? Failure)> AskAsync<T>(Func<Task<T>> ask)
        where T : class
    {
        try
        {
            return (await ask().ConfigureAwait(false), null);
        }
        catch (LoadoutBayException ex) when (!ex.NeedsNewerBay && !Ps2CardReader.Lost(ex))
        {
            return (null, ex);
        }
    }
}
