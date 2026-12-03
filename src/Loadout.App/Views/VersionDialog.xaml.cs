using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.Apps;

namespace Loadout.App;

// The version dialog (§13 of the Apps page's versions design): an owned modal window over Core's AppVersionChoice.
// Closing it without Install, Replace or Save is Cancel.
public partial class VersionDialog : LoadoutWindow
{
    private readonly VersionDialogModel _model;

    private VersionDialog(Window owner, VersionChoiceSetup setup)
    {
        InitializeComponent();
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // Never taller than the screen above the taskbar: the body scrolls, and Install and Cancel stay in sight.
        MaxHeight = SystemParameters.WorkArea.Height;
        _model = new VersionDialogModel(setup);
        DataContext = _model;
        AutomationProperties.SetName(this, _model.View.Title);
        Loaded += (_, _) =>
        {
            // From Versions…, the first focus is on the chosen version, so Enter installs nothing before a choice.
            if (_model.View.StartsOnVersion && ChosenWay() is { } way)
            {
                way.Focus();
            }
            else if (_model.CameBack && _model.View.ShowsReleases && _model.SelectedRelease is { } chosen)
            {
                // Back after a release was tried in vain: the release chosen now, which the note under the name is
                // about, not the name, which nothing is wrong with.
                ReleaseList.UpdateLayout();
                ReleaseList.ScrollIntoView(chosen);
                if (ReleaseList.ItemContainerGenerator.ContainerFromItem(chosen) is ListBoxItem row)
                {
                    row.Focus();
                }
                else
                {
                    ReleaseList.Focus();
                }
            }
            else if (_model.View.ShowsName)
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }
            else
            {
                ConfirmButton.Focus();
            }
        };
        // Once WPF has centred it on its owner, and again whenever it grows, as when the release list shows.
        ContentRendered += (_, _) => KeepOnScreen();
        SizeChanged += (_, _) =>
        {
            if (IsLoaded)
            {
                KeepOnScreen();
            }
        };
    }

    // The way of following that is chosen, as its radio button.
    private RadioButton? ChosenWay() => Descendants(WayList).OfType<RadioButton>().FirstOrDefault(button => button.IsChecked == true);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var below in Descendants(child))
            {
                yield return below;
            }
        }
    }

    // Centred on its owner, a tall dialog could reach past the work area's top or bottom: it is moved up or down into
    // it while it is on that screen.
    private void KeepOnScreen()
    {
        var area = SystemParameters.WorkArea;
        var middle = Left + (ActualWidth / 2);
        if (middle < area.Left || middle > area.Right)
        {
            return;
        }

        if (Top + ActualHeight > area.Bottom)
        {
            Top = Math.Max(area.Top, area.Bottom - ActualHeight);
        }
        else if (Top < area.Top)
        {
            Top = area.Top;
        }
    }

    // What was chosen, or null for Cancel.
    public static VersionPick? Ask(Window owner, VersionChoiceSetup setup)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(setup);
        var dialog = new VersionDialog(owner, setup);
        QuestionDialog.ChangeOpenCount(1);
        try
        {
            return dialog.ShowDialog() == true ? dialog._model.Pick : null;
        }
        finally
        {
            QuestionDialog.ChangeOpenCount(-1);
        }
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        if (_model.View.CanConfirm)
        {
            DialogResult = true;
        }
    }

    // A release tried in vain chosen anyway, as by UI Automation or a screen reader: the model refuses it and WPF reads
    // its release back into SelectedItem at once, while the row stays selected. Once that change is done, the list
    // selects the model's release again by its index, the one thing that still differs.
    private void ReleaseList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.OfType<VersionReleaseView>().Any(release => !release.Enabled))
        {
            Dispatcher.InvokeAsync(
                () => ReleaseList.SelectedIndex = _model.SelectedRelease is { } chosen ? ReleaseList.Items.IndexOf(chosen) : -1,
                DispatcherPriority.Input);
        }
    }

    // A release tried in vain isn't chosen by a click on it; its page's button still opens its page.
    private void TriedRelease_OnPreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: VersionReleaseView { Enabled: false } } item)
        {
            return;
        }

        static DependencyObject? Parent(DependencyObject child) =>
            child is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);

        for (var at = e.OriginalSource as DependencyObject; at is not null && !ReferenceEquals(at, item); at = Parent(at))
        {
            if (at is ButtonBase)
            {
                return;
            }
        }

        e.Handled = true;
    }

    // A release's page and the releases page: the button's Tag is the https address, opened in the default browser.
    private void OpenLink_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Uri uri } || uri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Nothing to open it with: the dialog stays as it is.
        }
    }
}

/// <summary>
/// The version dialog's release list. A release tried in vain stays an enabled row, so its page's button still works,
/// but tells UI Automation and a screen reader that it can't be chosen: its peer says it isn't enabled.
/// </summary>
public sealed class ReleaseListBox : ListBox
{
    protected override AutomationPeer OnCreateAutomationPeer() => new ListPeer(this);

    private sealed class ListPeer(ListBox owner) : ListBoxAutomationPeer(owner)
    {
        protected override ItemAutomationPeer CreateItemAutomationPeer(object item) => new RowPeer(item, this);
    }

    private sealed class RowPeer(object item, SelectorAutomationPeer list) : ListBoxItemAutomationPeer(item, list)
    {
        protected override bool IsEnabledCore() => Item is not VersionReleaseView { Enabled: false } && base.IsEnabledCore();
    }
}

/// <summary>
/// What the version dialog binds to: the pick, the view Core gives for it, and one line per way of following. The name
/// follows the choices until it is typed in.
/// </summary>
public sealed class VersionDialogModel : ObservableObject
{
    private readonly VersionChoiceSetup _setup;
    private VersionPick _pick;
    private VersionChoiceView _view;
    private bool _nameTyped;

    public VersionDialogModel(VersionChoiceSetup setup)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _pick = AppVersionChoice.Initial(setup);
        _view = AppVersionChoice.View(setup, _pick);
        Ways = [.. _view.Ways.Select(way => new WayChoice(this, way))];
        Releases = _view.Releases;
    }

    public VersionPick Pick => _pick;

    /// <summary>True when the dialog came back after a release was tried in vain.</summary>
    public bool CameBack => _setup.Failed.Count > 0;

    public VersionChoiceView View => _view;

    public IReadOnlyList<WayChoice> Ways { get; }

    /// <summary>The releases, the same list for every choice (Core gives the same for every pick), so the list keeps its items, its place and the keyboard's focus.</summary>
    public IReadOnlyList<VersionReleaseView> Releases { get; }

    public VersionReleaseView? SelectedRelease
    {
        get => Releases.FirstOrDefault(release => string.Equals(release.Tag, _pick.KeptTag, StringComparison.Ordinal));
        set
        {
            // A release tried in vain can't be chosen again (the dialog puts the list back on the one chosen).
            if (value is { Enabled: true } && !string.Equals(value.Tag, _pick.KeptTag, StringComparison.Ordinal))
            {
                Update(_pick with { KeptTag = value.Tag });
            }
        }
    }

    public bool HasRollingNote => _view.RollingNote.Length > 0;

    public bool IsBeside
    {
        get => !_pick.InPlace;
        set
        {
            if (value && _pick.InPlace)
            {
                Update(_pick with { InPlace = false });
            }
        }
    }

    public bool IsInPlace
    {
        get => _pick.InPlace;
        set
        {
            if (value && !_pick.InPlace)
            {
                Update(_pick with { InPlace = true });
            }
        }
    }

    public string Name
    {
        get => _pick.Name;
        set
        {
            if (!string.Equals(value, _pick.Name, StringComparison.Ordinal))
            {
                _nameTyped = true;
                Update(_pick with { Name = value ?? string.Empty });
            }
        }
    }

    public bool HasNote => _view.Note.Length > 0;

    public bool HasInPlaceNote => _view.InPlaceNote.Length > 0;

    internal bool IsChosen(FollowWay way) => _pick.Way == way;

    // A kept release starts as the one chosen before, else as Core says (the one Newest build names, else the newest
    // stable one).
    internal void Choose(FollowWay way)
    {
        if (way != _pick.Way)
        {
            Update(AppVersionChoice.Choose(_setup, _pick, way));
        }
    }

    private void Update(VersionPick pick)
    {
        if (!_nameTyped)
        {
            pick = pick with { Name = AppVersionChoice.DefaultName(_setup, pick) };
        }

        _pick = pick;
        _view = AppVersionChoice.View(_setup, pick);
        for (var i = 0; i < Ways.Count; i++)
        {
            Ways[i].Refresh(_view.Ways[i]);
        }

        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(SelectedRelease));
        OnPropertyChanged(nameof(IsBeside));
        OnPropertyChanged(nameof(IsInPlace));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(HasNote));
        OnPropertyChanged(nameof(HasInPlaceNote));
        OnPropertyChanged(nameof(HasRollingNote));
    }

    /// <summary>One way of following, as its radio button shows it.</summary>
    public sealed class WayChoice(VersionDialogModel owner, VersionWayView view) : ObservableObject
    {
        private VersionWayView _view = view;

        public VersionWayView View => _view;

        // What a screen reader names the item: its words, not the class's.
        public override string ToString() => _view.Label;

        public bool IsChosen
        {
            get => owner.IsChosen(_view.Way);
            set
            {
                if (value)
                {
                    owner.Choose(_view.Way);
                }
            }
        }

        internal void Refresh(VersionWayView view)
        {
            _view = view;
            OnPropertyChanged(nameof(View));
            OnPropertyChanged(nameof(IsChosen));
        }
    }
}
