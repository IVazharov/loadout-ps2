using System.Windows.Input;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// A link of the selected card's heading, an item of its right-click menu, or a button of its toolbar or SAVE DETAILS with its
/// item in the save list's right-click menu (Core's <see cref="CardCommandState"/>).
/// </summary>
public sealed class CardCommandItem : CommandItem
{
    internal CardCommandItem(CardCommand command, ICommand run)
        : base(run) => Command = command;

    /// <summary>What it does.</summary>
    public CardCommand Command { get; }

    internal void Update(CardCommandState state) => Update(state.Label, state.IsEnabled, state.Reason, state.Tip, state.StartsGroup);
}
