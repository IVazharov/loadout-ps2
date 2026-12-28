using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What every rule of the Files tab goes by: the page's read of the PS2's setup, and what its cards hold
/// (<see cref="CardFacts.OfPs2Slot"/>, from <see cref="Ps2CardReader"/>'s read at the Connect; null for a slot without a card
/// that reads). A top folder of a card the facts don't know is listed once before it is judged.
/// </summary>
public sealed record FilesContext(SetupSnapshot Setup, CardFacts? Card1, CardFacts? Card2)
{
    /// <summary>What is known of how this PS2 starts (<see cref="OplMoveLook.StartOf"/>), for the partitions OPL left; null for nothing.</summary>
    public OplStartSeen? Start { get; init; }

    /// <summary>The facts of the card a place is, or null.</summary>
    public CardFacts? Card(Place place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.Slot switch
        {
            0 => Card1,
            1 => Card2,
            _ => null,
        };
    }
}

/// <summary>
/// The PS2's places as <see cref="FilesReader.ReadPlacesAsync"/> read them, or as far as it has: the hard disk's partitions
/// (<see cref="Disk"/>, null without one, and when its list couldn't be read: <see cref="DiskError"/>), the free room no
/// partition takes (<see cref="DiskFree"/>, FREE_SPACE's bytes, which the HARD DISK heading shows; null when that wasn't read),
/// what is in the memory card slots (null when that wasn't read), whether a USB stick is in, and the room of each place by its
/// <see cref="Place.Root"/>.
/// </summary>
public sealed record PlacesRead(
    string Host,
    string? ConsoleKey,
    BayPartitions? Disk,
    long? DiskFree,
    IReadOnlyList<BayCardSlot>? Cards,
    bool StickIn,
    IReadOnlyDictionary<string, BayPlaceSpace> Spaces,
    DateTimeOffset At)
{
    /// <summary>The places whose room Loadout Bay couldn't tell, by <see cref="Place.Root"/>; one in neither has still to be read.</summary>
    public IReadOnlySet<string> SpacesUnread { get; init; } = new HashSet<string>();

    /// <summary>Why the hard disk's list of partitions wasn't read, in Loadout Bay's words; null when it was, and for a PS2 without a hard disk.</summary>
    public string? DiskError { get; init; }

    /// <summary>
    /// What Loadout Bay found wrong with the hard disk's list of games and partitions once reading it failed and a person asked for a look
    /// (<see cref="FilesReader.LookAtListAsync"/>, which changes nothing): whether it can be repaired, how, and in
    /// words. Null before that, where the list is whole, and when that couldn't be told.
    /// </summary>
    public BayPartitionCheck? BrokenList { get; init; }

    /// <summary>True where the disk's own error kept its list from being read and nobody has looked at it yet, which fills <see cref="BrokenList"/>.</summary>
    public bool ListUnread { get; init; }

    /// <summary>
    /// The partitions, by <see cref="Place.Root"/>, with a folder of OPL's at their top (<see cref="OplLost"/>); empty where OPL's setting isn't lost, as
    /// nobody looked then.
    /// </summary>
    public IReadOnlySet<string> WithOplFolders { get; init; } = new HashSet<string>();

    /// <summary>
    /// The places, by <see cref="Place.Root"/>, whose room is as it was read but may have changed since: it shows until
    /// <see cref="FilesReader.ReadRoomsAsync"/> has the new one.
    /// </summary>
    internal IReadOnlySet<string> Stale { get; init; } = new HashSet<string>();

    /// <summary>Whether a place's room, or that it can't be told, is known as it is now.</summary>
    internal bool HasRoom(Place place) => (Spaces.ContainsKey(place.Root) || SpacesUnread.Contains(place.Root)) && !Stale.Contains(place.Root);

    /// <summary>A place's room as it is now, null for none: a room that couldn't be told with <paramref name="unread"/>, else a place that isn't there.</summary>
    internal PlacesRead WithRoom(Place place, BayPlaceSpace? space, bool unread)
    {
        var spaces = new Dictionary<string, BayPlaceSpace>(Spaces);
        spaces.Remove(place.Root);
        if (space is not null)
        {
            spaces[place.Root] = space;
        }

        return this with
        {
            Spaces = spaces,
            SpacesUnread = space is null && unread ? new HashSet<string>(SpacesUnread) { place.Root } : SpacesUnread.Where(root => root != place.Root).ToHashSet(),
            Stale = Stale.Where(root => root != place.Root).ToHashSet(),
        };
    }

    /// <summary>The same with these places' rooms to be read again.</summary>
    internal PlacesRead Again(IEnumerable<Place> places) => this with { Stale = Stale.Concat(places.Select(place => place.Root)).ToHashSet() };

    /// <summary>The same without a place's room, which was of another stick: it is still to be read.</summary>
    internal PlacesRead Without(Place place) => WithRoom(place, null, unread: false);

    /// <summary>The same with every room still to be read told as not read: nothing reads it any more.</summary>
    internal PlacesRead GivenUp()
    {
        IEnumerable<Place> all = [.. (Disk?.Partitions ?? []).Where(partition => partition.MayChange).Select(Place.OfPartition).OfType<Place>(), Place.Card(0), Place.Card(1), Place.Stick];
        return this with
        {
            SpacesUnread = SpacesUnread.Concat(all.Select(place => place.Root).Where(root => !Spaces.ContainsKey(root))).ToHashSet(), Stale = new HashSet<string>(),
        };
    }
}
