namespace Loadout.App;

/// <summary>The Artwork page's part of several PS2s.</summary>
public sealed partial class ArtworkViewModel
{
    // The news that another PS2 answered, while it may still show.
    private PageStatus? _otherPs2;

    /// <summary>The PS2 meant answered a Connect: the news that another one did has been followed, and goes.</summary>
    internal void Ps2Answers()
    {
        if (_otherPs2 is not null && Status == _otherPs2 && IsIdle)
        {
            Status = IdleStatus();
        }

        _otherPs2 = null;
    }

    // This PC's pictures as they are for one PS2, with what only that one had. The look at a drive finds the kinds this PC has nothing of, which are for all.
    private Loadout.Artwork.ArtworkCache Pictures(Loadout.Bay.ListedPs2? ps2) => _cache.For(ps2?.ConsoleKey);

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesPs2"/>
    internal Func<bool> LeavesPs2 { get; set; } = () => false;

    /// <inheritdoc cref="InstalledGamesViewModel.Going"/>
    internal Func<(string Headline, string Detail)?> Going { get; set; } = () => null;

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesChanged"/>
    internal void LeavesChanged() => OnPropertyChanged(nameof(CanSend));

    /// <inheritdoc cref="AppsViewModel.Ps2Name"/>
    internal Func<string?> Ps2Name { get; set; } = () => null;

    /// <summary>
    /// Another PS2 is picked: the games of this one go, with the news of what was sent there. A download goes on, as it is for this PC, and with a
    /// drive picked the page shows that one's.
    /// </summary>
    internal void ClearPs2()
    {
        Refresh();
        if (IsIdle && _drive() is null)
        {
            Status = IdleStatus();
        }
    }
}
