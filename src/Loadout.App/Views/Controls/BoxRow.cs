using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// Boxes in a row, made from a list, such as OPL's eight modes. A screen reader finds what is drawn: WPF's own tree of such a list has a row for each
/// item, which stays without its box where the tree was asked for before the boxes were drawn, as on a page come back to.
/// </summary>
public sealed class BoxRow : ItemsControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // Drawn now, or with other boxes in it: what the tree had before then goes.
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
    }

    private sealed class Peer(BoxRow owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(BoxRow);
    }
}
