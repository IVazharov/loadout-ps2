using Loadout.Core;

namespace Loadout.Library;

/// <summary>What Find a game goes by of a row: its key in the list, its title, its disc ID, and its file's name where the page has files.</summary>
public sealed record FindableGame(string Key, string? Title, string? DiscId, string? File = null);

/// <summary>
/// Find a game, the box over the lists of Installed Games, Install and Artwork: which rows the list shows, when the box is there, and when
/// what was typed goes by itself. What it hides is never selected, so nothing acts on it (each page's own part).
/// </summary>
public sealed class GameFind
{
    /// <summary>The box is there from so many games on: below that, the list is short, and a letter typed in it jumps to the title.</summary>
    public const int OfferedFrom = 10;

    private IReadOnlyList<FindableGame> _games = [];

    // The game with changes not saved, or the several, which stay shown whatever is typed: selecting another would drop them.
    private IReadOnlyCollection<string> _kept = [];
    private bool _inUse;

    /// <summary>What the box holds, as typed; empty for none.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>True while it holds more than spaces.</summary>
    public bool IsOn => !string.IsNullOrWhiteSpace(Text);

    /// <summary>How many of the list's games it shows; null while nothing is typed, as then it shows them all.</summary>
    public int? Found => IsOn ? _games.Count(Shows) : null;

    /// <summary>True when it hides every game of the list.</summary>
    public bool NothingMatches => IsOn && _games.Count > 0 && !_games.Any(Shows);

    /// <summary>
    /// Whether the box is there: from <see cref="OfferedFrom"/> games on, while it holds text, and while the keyboard is in it, as after Ctrl+F
    /// in a shorter list (<see cref="Use"/>).
    /// </summary>
    public bool IsOffered => _games.Count >= OfferedFrom || Text.Length > 0 || (_inUse && _games.Count > 0);

    /// <summary>Whether the list shows a game.</summary>
    public bool Shows(FindableGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return !IsOn || _kept.Contains(game.Key, StringComparer.Ordinal) || Matches(game);
    }

    /// <summary>The box's text, as typed; <paramref name="unsaved"/> are the keys of the games with changes not saved, null for none.</summary>
    public void Type(string text, IReadOnlyCollection<string>? unsaved = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        (Text, _kept) = (text, unsaved ?? []);
    }

    /// <summary>
    /// The list's games as read now. The text stays, as over Connect again, unless it would hide a game that is new there or has another title:
    /// one just added, installed or renamed, which the person looks for next.
    /// </summary>
    public void Read(IReadOnlyList<FindableGame> games, IReadOnlyCollection<string>? unsaved = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        var before = _games.ToHashSet();
        (_games, _kept) = (games, unsaved ?? []);
        if (IsOn && games.Any(game => !before.Contains(game) && !Shows(game)))
        {
            Clear();
        }
    }

    /// <summary>A game that must be seen, as the one just saved: the text goes if it hides it. True when it went.</summary>
    public bool MustShow(FindableGame game)
    {
        if (Shows(game))
        {
            return false;
        }

        Clear();
        return true;
    }

    /// <summary>The keyboard is in the box, or comes there by Ctrl+F; false once it left it.</summary>
    public void Use(bool inUse) => _inUse = inUse;

    /// <summary>Show all, Esc, another drive or PS2 picked, an install that begins: every game is shown again.</summary>
    public void Clear() => (Text, _kept) = (string.Empty, []);

    private bool Matches(FindableGame game) => FindText.Matches(Text, game.DiscId, game.Title, game.File);
}
