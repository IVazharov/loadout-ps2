using System.Collections.ObjectModel;
using System.Windows.Input;
using Loadout.Files;

namespace Loadout.App;

/// <summary>A button of the Files tab's toolbar, or an item of one of its menus (Core's <see cref="FileCommandState"/>).</summary>
public sealed class FileCommandItem : CommandItem
{
    private bool _isChecked;

    internal FileCommandItem(FileCommand command, ICommand run, ObservableCollection<FileCommandItem>? menu = null)
        : base(run)
    {
        Command = command;
        Menu = menu;
    }

    /// <summary>What it does.</summary>
    public FileCommand Command { get; }

    /// <summary>The menu its button opens; null for a button that does something itself.</summary>
    public ObservableCollection<FileCommandItem>? Menu { get; }

    public bool HasMenu => Menu is not null;

    /// <summary>For Sort by: true for the column the list is sorted by.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        private set => SetField(ref _isChecked, value);
    }

    /// <summary>The key that does the same in the list, as a menu shows it; empty for none.</summary>
    public string Key => Command switch
    {
        FileCommand.Open => "Enter",
        FileCommand.NewFolder => "Ctrl+Shift+N",
        FileCommand.Rename => "F2",
        FileCommand.Delete => "Del",
        _ => string.Empty,
    };

    internal void Update(FileCommandState state)
    {
        Update(state.Label, state.IsEnabled, state.Reason, state.Tip, state.StartsGroup);
        IsChecked = state.Checked;
    }

    /// <summary>Makes <paramref name="items"/> these, an item that stays the same object.</summary>
    internal static void Sync(ObservableCollection<FileCommandItem> items, IReadOnlyList<FileCommandState> states, Func<FileCommand, FileCommandItem> make)
    {
        var known = items.ToDictionary(item => item.Command);
        var now = states.Select(state => known.GetValueOrDefault(state.Command) ?? make(state.Command)).ToList();
        for (var i = 0; i < now.Count; i++)
        {
            now[i].Update(states[i]);
        }

        CardsTabViewModel.SyncList(items, now);
    }
}
