using System.Collections.ObjectModel;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>A drive in the list of <see cref="BayStickViewModel"/>; its lines follow the drive as it is plugged in now.</summary>
public sealed class BayStickItem(BayStickRow row) : ObservableObject
{
    private BayStickRow _row = row;

    public DriveTarget Drive => _row.Drive;

    public string Name => _row.Name;

    public string Detail => _row.Detail;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Name + ", " + Detail;

    internal void Show(BayStickRow now)
    {
        _row = now;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Detail));
    }
}

/// <summary>
/// The dialog "Put Loadout Bay on a USB stick": it shows what Core's <see cref="BayStick"/> says of the drives plugged in, which it follows while it
/// is open, and presses Copy. Whoever shows it disposes it once it is closed.
/// </summary>
public sealed class BayStickViewModel : ObservableObject, IDisposable
{
    private readonly TargetPicker _target;
    private readonly Func<DriveTarget, bool> _busy;
    private readonly Func<DriveTarget, CancellationToken, Task<BayStickResult>> _copy;
    private readonly Func<DriveTarget, BayStickLook> _look;

    // What was found on each drive looked at, by the drive as it was then; null while it is looked at.
    private readonly Dictionary<(string Root, string Key, long Free), BayStickLook?> _looks = [];
    private BayStick _stick;
    private BayStickView _view;
    private CancellationTokenSource? _stop;
    private bool _showing;
    private bool _closed;

    /// <param name="target">The drives plugged in, which the target picker reads; its pick is left alone.</param>
    /// <param name="busy">Whether Loadout writes to a drive, prepares or ejects it.</param>
    /// <param name="copy">Copies the file to the drive chosen, and says how that ended.</param>
    /// <param name="look">Looks at a drive for what the note goes by; it is never called on the window's thread.</param>
    public BayStickViewModel(
        TargetPicker target, Func<DriveTarget, bool> busy, long elfBytes, Func<DriveTarget, CancellationToken, Task<BayStickResult>> copy, Func<DriveTarget, BayStickLook> look)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _busy = busy ?? throw new ArgumentNullException(nameof(busy));
        _copy = copy ?? throw new ArgumentNullException(nameof(copy));
        _look = look ?? throw new ArgumentNullException(nameof(look));
        CopyCommand = new AsyncRelayCommand(CopyAsync);
        _stick = BayStick.Open(target.Drives, elfBytes);
        _view = View();
        target.DrivesRead += OnDrivesRead;
        if (target.Eject is { } eject)
        {
            // Told each time something starts or stops writing to a drive.
            eject.PropertyChanged += OnUseChanged;
        }

        Show();
    }

    public ObservableCollection<BayStickItem> Rows { get; } = [];

    /// <summary>The row chosen; set by the list, for the person's own choice.</summary>
    public BayStickItem? Selected
    {
        get => _view.Chosen is { } chosen ? Rows.FirstOrDefault(row => IsSame(row.Drive, chosen)) : null;
        set
        {
            // A row that goes takes the list's choice with it: only a person's counts.
            if (!_showing && value is not null)
            {
                Pick(value);
            }
        }
    }

    public string NoteHeadline => _view.Headline;

    public bool HasNoteHeadline => NoteHeadline.Length > 0;

    public string Note => _view.Note;

    public bool NoteWarns => _view.Warns;

    /// <summary>The box for an exFAT stick shows.</summary>
    public bool OffersAnyway => _view.OffersAnyway;

    public bool Anyway
    {
        get => _stick.Anyway;
        set
        {
            _stick = _stick with { Anyway = value };
            Show();
        }
    }

    public string NotListed => _view.NotListed;

    public bool HasNotListed => NotListed.Length > 0;

    /// <summary>Copies to the drive chosen, while <see cref="CanCopy"/>.</summary>
    public ICommand CopyCommand { get; }

    public bool CanCopy => _view.CanCopy && !IsCopying;

    public bool IsCopying => _stop is not null;

    /// <summary>The list and the box are on.</summary>
    public bool CanChoose => !IsCopying;

    public string CopyLabel => IsCopying ? BayStickTexts.Copying : "_" + _view.CopyLabel;

    /// <summary>The same for a screen reader, which finds no text of its own in a button with a spinner.</summary>
    public string CopyName => IsCopying ? BayStickTexts.Copying : _view.CopyLabel;

    /// <summary>Enter is Copy while that is on, else Cancel; while it copies it is neither, as a key held down would end what it just began.</summary>
    public bool CancelIsDefault => !CanCopy && !IsCopying;

    /// <summary>Loadout Bay is on the stick: the dialog closes.</summary>
    public event EventHandler? Closes;

    /// <summary>The person chose a row, the one already chosen included: nothing plugged in later takes its place then.</summary>
    public void Pick(BayStickItem row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (CanChoose)
        {
            _stick = _stick.Pick(row.Drive);
            Show();
        }
    }

    /// <summary>Reads the drives again, as when the person comes back from File Explorer, where they made room.</summary>
    public void LookAgain()
    {
        if (!IsCopying && !_closed)
        {
            _ = _target.RefreshAsync();
        }
    }

    /// <summary>The dialog closed: a copy under way stops, and removes what it wrote.</summary>
    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _stop?.Cancel();
        _target.DrivesRead -= OnDrivesRead;
        if (_target.Eject is { } eject)
        {
            eject.PropertyChanged -= OnUseChanged;
        }
    }

    private async Task CopyAsync()
    {
        // What the button showed may be over.
        Show();
        if (_closed || !CanCopy || _view.Chosen is not { } drive)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _stop = stop;
        _stick = _stick.Pressed();
        Show();
        BayStickResult result;
        try
        {
            result = await _copy(drive, stop.Token).ConfigureAwait(true);
        }
        finally
        {
            _stop = null;
        }

        if (_closed)
        {
            return;
        }

        if (result.IsThere)
        {
            Closes?.Invoke(this, EventArgs.Empty);
            return;
        }

        _stick = _stick.Failed(drive, BayStickTexts.Failure(drive, result, _stick.ElfBytes));
        Show();
        _ = _target.RefreshAsync();
    }

    private void OnDrivesRead(object? sender, EventArgs e)
    {
        // While it copies all stays as it was at the press, also as the stick fills up by the file; a copy that failed has the drives read again.
        if (!IsCopying)
        {
            _stick = _stick.Plugged(_target.Drives);
            Show();
        }
    }

    private void OnUseChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DriveEjectViewModel.CanEject))
        {
            Show();
        }
    }

    // The dialog's own copy is on the list of what writes to the drive too: that is no reason to wait.
    private BayStickView View() => _stick.View(drive => !IsCopying && _busy(drive), drive => _looks.GetValueOrDefault((drive.Root, drive.Key, drive.FreeBytes)));

    private void Show()
    {
        var said = _view.Note;
        _view = View();
        _showing = true;
        try
        {
            ShowRows();
        }
        finally
        {
            _showing = false;
        }

        foreach (var name in Shown)
        {
            OnPropertyChanged(name);
        }

        // Only another text: a screen reader says the note each time it is told of.
        if (_view.Note != said)
        {
            OnPropertyChanged(nameof(Note));
        }

        if (_view.Chosen is { } chosen)
        {
            _ = LookAsync(chosen);
        }
    }

    private static readonly string[] Shown =
    [
        nameof(Selected), nameof(NoteHeadline), nameof(HasNoteHeadline), nameof(NoteWarns), nameof(OffersAnyway), nameof(Anyway), nameof(NotListed),
        nameof(HasNotListed), nameof(CanCopy), nameof(IsCopying), nameof(CanChoose), nameof(CopyLabel), nameof(CopyName), nameof(CancelIsDefault),
    ];

    // The rows in place, so the keyboard stays on the one it is on.
    private void ShowRows()
    {
        for (var i = 0; i < _view.Rows.Count; i++)
        {
            var at = Enumerable.Range(i, Rows.Count - i).FirstOrDefault(j => IsSame(Rows[j].Drive, _view.Rows[i].Drive), -1);
            if (at < 0)
            {
                Rows.Insert(i, new BayStickItem(_view.Rows[i]));
                continue;
            }

            if (at != i)
            {
                Rows.Move(at, i);
            }

            Rows[i].Show(_view.Rows[i]);
        }

        while (Rows.Count > _view.Rows.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }
    }

    // Whether a loadout-bay.elf is on it, and an exFAT one's games, off the window: the note follows once it is known.
    private async Task LookAsync(DriveTarget drive)
    {
        var id = (drive.Root, drive.Key, drive.FreeBytes);
        if (!_looks.TryAdd(id, null))
        {
            return;
        }

        var look = await Task.Run(() => _look(drive)).ConfigureAwait(true);
        _looks[id] = look;
        if (!_closed)
        {
            Show();
        }
    }

    private static bool IsSame(DriveTarget one, DriveTarget other) => BayStick.Now(one, [other]) is not null;
}
