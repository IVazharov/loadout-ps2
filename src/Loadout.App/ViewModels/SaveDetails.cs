using System.Windows.Media;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// SAVE DETAILS under the save list (Core's <see cref="SaveDetailsView"/>): the save's icon at 96 × 96 over its
/// <c>icon.sys</c>'s background colours, the plain card icon until it is there, the title's two lines, the muted lines under
/// them, a locked row's reason in full, and whether "Show the backups" and "Restore…" show; for several, their count and KB; for none, what to do. It stays the same
/// object, so the panel never jumps.
/// </summary>
public sealed class SaveDetails : ObservableObject
{
    private SaveDetailsView _view = new(SaveDetailsKind.None, string.Empty, null, [CardTexts.DetailsNone], null, null, false, false) { Low = [CardTexts.DetailsNone] };
    private ImageSource? _icon;
    private ImageSource? _background;
    private double _backgroundOpacity;

    public SaveDetailsKind Kind => _view.Kind;

    /// <summary>The title's first line; with several, "3 saves · 596 KB"; empty with none.</summary>
    public string Title => _view.Title;

    public bool HasTitle => _view.Title.Length > 0;

    /// <summary>The title's second line; null for none.</summary>
    public string? Title2 => _view.Title2;

    public bool HasTitle2 => _view.Title2 is not null;

    /// <summary>The muted lines: the game, the size, time and folder (or where a backup came from), and the backups.</summary>
    public IReadOnlyList<string> Lines => _view.Lines;

    /// <summary>In a low window (Core's <see cref="SaveDetailsRoom"/>): the save's name, on one line, or what the panel says without one.</summary>
    public string LowTitle => _view.Low.Count > 0 ? _view.Low[0] : string.Empty;

    /// <summary>The lines under it there: its folder, its backups, its game.</summary>
    public IReadOnlyList<string> LowLines => [.. _view.Low.Skip(1)];

    /// <summary>A locked row's reason in full; null for none.</summary>
    public string? Reason => _view.Reason;

    public bool HasReason => _view.Reason is not null;

    public bool ShowsBackups => _view.ShowsBackups;

    public bool ShowsRestore => _view.ShowsRestore;

    /// <summary>True for one save or a locked row, whose icon shows at the left.</summary>
    public bool ShowsIcon => _view.Kind is SaveDetailsKind.One or SaveDetailsKind.Locked;

    /// <summary>The icon's name for a screen reader: "Icon of KINGDOM HEARTS II".</summary>
    public string IconName => CardTexts.IconOf(_view.Title);

    /// <summary>The save's icon at 96 × 96 (or its list icon made larger, until the larger one is drawn); null without one.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        private set => SetField(ref _icon, value);
    }

    /// <summary>The PS2 browser's background behind the icon, from the save's <c>icon.sys</c>; null without one.</summary>
    public ImageSource? Background
    {
        get => _background;
        private set => SetField(ref _background, value);
    }

    /// <summary>How opaque that background is, from the save's <c>icon.sys</c>.</summary>
    public double BackgroundOpacity
    {
        get => _backgroundOpacity;
        private set => SetField(ref _backgroundOpacity, value);
    }

    internal void Update(SaveDetailsView view, ImageSource? background)
    {
        // Its lines are a new list each time: the same lines are the same view.
        if ((_view with { Lines = view.Lines, Low = view.Low }) == view && _view.Lines.SequenceEqual(view.Lines) && _view.Low.SequenceEqual(view.Low) && ReferenceEquals(_background, background))
        {
            return;
        }

        _view = view;
        Background = background;
        BackgroundOpacity = view.Sys?.BackgroundAlpha ?? 0;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>True until the save's icon is there, and for one that can't be drawn: the plain card icon, over no colours (<see cref="SaveDetailsPicture"/>).</summary>
    public bool ShowsPlainIcon => _view.PictureWith(_icon is not null) == SaveDetailsPicture.PlainCard;

    /// <summary>True while the icon shows, over its background.</summary>
    public bool ShowsPicture => _view.PictureWith(_icon is not null) == SaveDetailsPicture.Icon;

    internal void ShowIcon(ImageSource? icon)
    {
        Icon = icon;
        OnPropertyChanged(nameof(ShowsPlainIcon));
        OnPropertyChanged(nameof(ShowsPicture));
    }
}
