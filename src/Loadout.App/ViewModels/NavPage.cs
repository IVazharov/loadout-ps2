namespace Loadout.App;

public sealed class NavPage : ObservableObject
{
    private object _content = null!;

    public required string Title { get; init; }

    /// <summary>What the page shows; Installed Games swaps it when the target picker moves between the PS2 and a drive.</summary>
    public required object Content
    {
        get => _content;
        set => SetField(ref _content, value);
    }

    /// <summary>The page's place in the rail, 1 to 9, which is also its Ctrl+number shortcut.</summary>
    public required int Number { get; init; }

    /// <summary>What is on the page that its name doesn't say, under it in the tooltip; null where the name says it.</summary>
    public string? Has { get; init; }

    public string ToolTip => Title + " (Ctrl+" + Number + ")" + (Has is null ? string.Empty : "\n" + Has);
}
