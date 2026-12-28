using System.Windows.Input;

namespace Loadout.App;

/// <summary>
/// A line under the Start-up menu tab's heading about what the menu starts from a partition OPL left (Core's <see cref="Loadout.Setup.OplMenuNote"/>):
/// <paramref name="Button"/> is empty for one that only tells, else its tooltip is <paramref name="Tip"/>, or why it is off.
/// </summary>
public sealed record MenuStartsLeft(string Text, string Button, bool IsOn, string? Tip, ICommand Run)
{
    public bool HasButton => Button.Length > 0;
}
