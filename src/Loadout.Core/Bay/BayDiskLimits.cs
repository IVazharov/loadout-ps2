namespace Loadout.Bay;

/// <summary>
/// Where new partitions must end on each PS2's hard disk, as this session learned it (<see cref="BayLibrary.Limit"/>).
/// A PS2 is asked at each read until its Loadout Bay tells it, a limit or none, so one updated during a Connect is
/// asked again at the next; then it is kept, for the free-space line of every later read.
/// </summary>
public sealed class BayDiskLimits
{
    private readonly Dictionary<string, BayDiskLimit?> _told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True until the PS2 at <paramref name="host"/> has told its limit this session.</summary>
    public bool ShouldAsk(string host) => !_told.ContainsKey(host);

    /// <summary>
    /// Keeps what a read of the PS2 at <paramref name="host"/> told; true when it told it for the first time this
    /// session, false when it didn't tell it or had already.
    /// </summary>
    public bool Learn(string host, BayLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (!library.LimitTold || _told.ContainsKey(host))
        {
            return false;
        }

        _told[host] = library.Limit;
        return true;
    }

    /// <summary>The limit the PS2 at <paramref name="host"/> told; null when it has none, or hasn't told it.</summary>
    public BayDiskLimit? For(string host) => _told.GetValueOrDefault(host);
}
