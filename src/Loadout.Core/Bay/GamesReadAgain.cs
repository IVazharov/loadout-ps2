namespace Loadout.Bay;

/// <summary>
/// Whether Installed Games, whose read Install and Back up discs go by too, is from before a change of the hard disk that another page
/// made, and may read it again by itself: only where its last Connect reached that very PS2, and only from it. A list from before the new Loadout Bay
/// ran there names no PS2, and is taken for the one at its address (<see cref="ListedPs2.MayBe"/>): nothing is written by this.
/// </summary>
public sealed class GamesReadAgain
{
    private ListedPs2? _old;

    /// <summary>
    /// The hard disk of <paramref name="ps2"/> changed. <paramref name="reached"/> is the PS2 Installed Games' last Connect read, or whose
    /// list of games it couldn't read, which the change may have mended; null where nobody connected there, or no PS2 answered.
    /// </summary>
    public void Changed(ListedPs2 ps2, ListedPs2? reached)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        if (reached is not null && ps2.MayBe(reached))
        {
            _old = ps2;
        }
    }

    /// <summary>
    /// A page that shows the games is on screen and nothing keeps it from reading: whether it reads now. Asked once for each change.
    /// Nothing is read where that PS2 is no longer the one of its last Connect, or not the one that is at <paramref name="address"/>, as far
    /// as Loadout knows: by <paramref name="shown"/>, the PS2 that PS2 Setup shows (null for none), else by the change.
    /// </summary>
    public bool Reads(ListedPs2? reached, ListedPs2? shown, string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var old = _old;
        _old = null;
        return old is not null && reached is not null && old.MayBe(reached) && (shown is null || old.MayBe(shown))
            && string.Equals((shown ?? old).Host.Trim(), address.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
