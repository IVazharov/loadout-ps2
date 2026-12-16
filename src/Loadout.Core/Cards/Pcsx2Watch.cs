namespace Loadout.Cards;

/// <summary>
/// Whether PCSX2 closed or started since this PC's cards were read (Tester J's J6, fix round 10b). While the Memory cards tab is
/// shown, a cheap check every <see cref="Every"/> asks <see cref="Changed"/>; true asks for one read of this PC, which lists
/// PCSX2's cards again, writable or only read, and says what it found (<see cref="Listed"/>). One read is asked for each
/// change, not one per check while it waits.
/// </summary>
public sealed class Pcsx2Watch
{
    // Whether PCSX2 ran as this PC's cards were last read (null before the first read), and the state a read was asked for.
    private bool? _listed;
    private bool? _asked;

    /// <summary>How often the tab, while shown, checks whether PCSX2 runs.</summary>
    public static TimeSpan Every { get; } = TimeSpan.FromSeconds(2);

    /// <summary>A read of this PC found PCSX2 running or not, and lists its cards so.</summary>
    public void Listed(bool running)
    {
        _listed = running;
        _asked = null;
    }

    /// <summary>
    /// True when PCSX2 runs (<paramref name="running"/>) otherwise than this PC's cards were listed, and no read was asked for
    /// that yet: this PC is to be read again. Before the first read, never.
    /// </summary>
    public bool Changed(bool running)
    {
        if (_listed is not { } listed || listed == running)
        {
            _asked = null;
            return false;
        }

        if (_asked == running)
        {
            return false;
        }

        _asked = running;
        return true;
    }
}
