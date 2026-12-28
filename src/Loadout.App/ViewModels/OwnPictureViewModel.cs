using System.IO;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;

namespace Loadout.App;

/// <summary>What the window for a person's own picture did, for the page to go on with: the picture is kept on this PC by then, or gone there.</summary>
public sealed record OwnPictureDone(OplArtKind Kind, bool TookAway);

/// <summary>
/// The window "Picture for …": what the game has now, what it would have, and the part of the picture that shows. Both are drawn from the finished
/// file, so that what the person sees is what the PS2 gets. The file they chose is read once, into memory, and never written.
/// </summary>
public sealed class OwnPictureViewModel : ObservableObject
{
    private readonly ArtworkGame _game;
    private readonly ArtworkCache _cache;
    private readonly Func<string?> _ask;
    private readonly RelayCommand _choose;
    private readonly RelayCommand _use;
    private readonly RelayCommand _takeAway;
    private PictureKindItem _kind;
    private CachedArtwork? _now;
    private PicturePixels? _picture;
    private string? _file;
    private byte[]? _new;
    private PictureShow _show = PictureShow.Middle;
    private Task _making = Task.CompletedTask;
    private Task _keeping = Task.CompletedTask;
    private int _asked;
    private bool _isReading;
    private bool _isKeeping;
    private string _note = string.Empty;
    private bool _noteIsError;

    // The kinds this PC had nothing of as the window opened, but for the person's own, looked for on the PS2 or drive _there: null while that runs, then
    // whether it could.
    private IReadOnlyList<OplArtKind> _lacked = [];
    private IReadOnlyList<OplArtKind> _found = [];
    private string _there = string.Empty;
    private bool? _couldLook;

    /// <param name="ask">Asks for a picture file; null when none was chosen.</param>
    public OwnPictureViewModel(ArtworkGame game, ArtworkCache cache, Func<string?> ask)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _ask = ask ?? throw new ArgumentNullException(nameof(ask));
        _kind = Kinds[0];
        _now = _cache.TryGet(game.DiscId, _kind.Kind);
        _choose = new RelayCommand(() =>
        {
            if (CanChoose && _ask() is { } path)
            {
                _ = ReadAsync(path);
            }
        });
        _use = new RelayCommand(() =>
        {
            if (CanUse)
            {
                _keeping = UseAsync();
            }
        });
        _takeAway = new RelayCommand(() =>
        {
            if (CanTakeAway)
            {
                _keeping = TakeAwayAsync();
            }
        });
    }

    public string Title => OwnPictureTexts.Title(_game.Title);

    /// <summary>What the picture can be, the cover first.</summary>
    public IReadOnlyList<PictureKindItem> Kinds { get; } = [.. OplArtCatalog.Kinds.Select(kind => new PictureKindItem(kind))];

    /// <summary>USE IT AS: the picture chosen stays, and is cut anew for it.</summary>
    public PictureKindItem Kind
    {
        get => _kind;
        set
        {
            // A combo box says null while its list is made.
            if (value is not null && SetField(ref _kind, value))
            {
                (_show, _new) = (PictureShow.Middle, null);
                _now = _cache.TryGet(_game.DiscId, value.Kind);
                Say(string.Empty);
                Changed();
                Make();
            }
        }
    }

    public ArtworkPreview? NowPicture => _now is null ? null : ArtworkPreview.FromBytes(_now.Content);

    public string NowText => !IsUnsure ? OwnPictureTexts.Now(_now, FoundOn) : _couldLook is null ? OwnPictureTexts.Looking(_there) : OwnPictureTexts.NotLooked(_there);

    public string NowSpoken => !IsUnsure ? OwnPictureTexts.NowSpoken(_now, _kind.Kind, FoundOn) : OwnPictureTexts.NowSpoken(_kind.Kind, _there, looks: _couldLook is null);

    // Whether the game may have one where nobody could look, or not yet.
    private bool IsUnsure => _now is null && _couldLook != true && _lacked.Contains(_kind.Kind);

    private string? FoundOn => _now is { IsOwn: false } && _found.Contains(_kind.Kind) ? _there : null;

    /// <summary>The finished picture; null until there is one.</summary>
    public ArtworkPreview? NewPicture => _new is null ? null : ArtworkPreview.FromBytes(_new);

    /// <summary>The file's name under NEW, or what to do.</summary>
    public string NewText => _file ?? OwnPictureTexts.NothingChosen;

    public string NewSpoken => OwnPictureTexts.NewSpoken(_picture is null ? null : _file, _show, Shape);

    /// <summary>Whether SHOW is there: only for a picture of another shape than the artwork's.</summary>
    public bool HasShow => Shape != PictureShape.Same;

    public string StartLabel => OwnPictureTexts.Show(PictureShow.Start, Shape);

    public string EndLabel => OwnPictureTexts.Show(PictureShow.End, Shape);

    public PictureShow Show
    {
        get => _show;
        set
        {
            // Once Use it is pressed, what was there then is kept.
            if (CanChoose && SetField(ref _show, value))
            {
                OnPropertyChanged(nameof(NewSpoken));
                Make();
            }
        }
    }

    /// <summary>What is to be said of the picture chosen; empty for nothing.</summary>
    public string Note
    {
        get => _note;
        private set => SetField(ref _note, value);
    }

    /// <summary>Whether the picture can't be used, or couldn't be kept; false for a note about one that can.</summary>
    public bool NoteIsError
    {
        get => _noteIsError;
        private set => SetField(ref _noteIsError, value);
    }

    /// <summary>True while a picture file is read, which takes a moment for a large photo.</summary>
    public bool IsReading
    {
        get => _isReading;
        private set
        {
            if (SetField(ref _isReading, value))
            {
                Tell();
            }
        }
    }

    /// <summary>True while the picture is being kept or taken away on this PC: the window then stays, and closes by itself.</summary>
    public bool IsKeeping
    {
        get => _isKeeping;
        private set
        {
            if (SetField(ref _isKeeping, value))
            {
                Tell();
            }
        }
    }

    public bool CanChoose => !IsKeeping;

    public bool CanUse => _picture is not null && !IsReading && !IsKeeping;

    /// <summary>Whether the kind shown is the person's own now.</summary>
    public bool CanTakeAway => _cache.Own.Has(_game.DiscId, _kind.Kind) && !IsKeeping;

    /// <summary>Enter is Choose a picture… until there is one to use.</summary>
    public bool ChooseIsDefault => !CanUse;

    public ICommand ChooseCommand => _choose;

    public ICommand UseCommand => _use;

    public ICommand TakeAwayCommand => _takeAway;

    /// <summary>What was done, once the window has closed itself; null where it was closed without.</summary>
    public OwnPictureDone? Done { get; private set; }

    /// <summary>Until what Use it or Take my picture away began is over: the page waits for it, however the window was closed.</summary>
    public Task Ended => _keeping;

    /// <summary>The window closes.</summary>
    public event EventHandler? Closes;

    /// <summary>A picture was read and can be used: the keyboard goes to Use it.</summary>
    public event EventHandler? PictureRead;

    /// <summary>
    /// Looks on the PS2 or the drive, <paramref name="where"/>, for the kinds this PC has nothing of but the person's own: NOW then shows what the game has
    /// there, and it is on this PC, beneath their own. <paramref name="look"/> copies them and says whether it could look.
    /// </summary>
    public async Task LookAsync(string where, Func<IReadOnlyList<OplArtKind>, Task<bool>> look)
    {
        ArgumentNullException.ThrowIfNull(look);
        _lacked = [.. OplArtCatalog.Kinds.Where(kind => _cache.Downloaded(_game.DiscId, kind) is null)];
        if (_lacked.Count == 0)
        {
            return;
        }

        (_there, _couldLook) = (where, null);
        NowChanged();
        _couldLook = await look(_lacked);
        _found = [.. _lacked.Where(kind => _cache.Downloaded(_game.DiscId, kind) is not null)];
        _now = _cache.TryGet(_game.DiscId, _kind.Kind);
        NowChanged();
    }

    /// <summary>Whether <see cref="LookAsync"/> found any: this PC has more of the game's artwork than before.</summary>
    public bool HasFound => _found.Count > 0;

    /// <summary>Files dropped on the window: one picture.</summary>
    public Task DropAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!CanChoose || paths.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (paths.Count > 1)
        {
            Say(OwnPictureTexts.OneAtATime);
            return Task.CompletedTask;
        }

        return ReadAsync(paths[0]);
    }

    /// <summary>Reads a picture file and shows what the game would get of it.</summary>
    public async Task ReadAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var asked = ++_asked;
        (_picture, _new, _file, _show) = (null, null, Path.GetFileName(path), PictureShow.Middle);
        Say(string.Empty);
        IsReading = true;
        Changed();
        var (picture, problem) = await Task.Run(() => PictureFile.Read(path));

        // Another one was chosen meanwhile.
        if (asked != _asked)
        {
            return;
        }

        _picture = picture;
        if (picture is null)
        {
            Say(OwnPictureTexts.Problem(problem), isError: true);
        }

        Make();
        await _making;
        if (asked != _asked)
        {
            return;
        }

        IsReading = false;
        Changed();
        if (CanUse)
        {
            PictureRead?.Invoke(this, EventArgs.Empty);
        }
    }

    // Makes the file anew for the kind and the part chosen. Of several asked for in a row the last is shown.
    private void Make()
    {
        if (_picture is { } picture)
        {
            _making = MakeAsync(picture, _kind.Kind, _show);
        }
    }

    private async Task MakeAsync(PicturePixels picture, OplArtKind kind, PictureShow show)
    {
        var made = await Task.Run(() => OwnPicture.Make(picture, kind, show));
        if (!ReferenceEquals(picture, _picture) || kind != _kind.Kind || show != _show)
        {
            return;
        }

        _new = made;
        Say(OwnPicture.IsSmall(picture, kind, show) ? OwnPictureTexts.Small : string.Empty);
        Changed();
    }

    private async Task UseAsync()
    {
        IsKeeping = true;
        try
        {
            // What was chosen last, also where it was only just clicked.
            await _making;
            var (kind, picture) = (_kind.Kind, _new!);
            await Task.Run(() => _cache.Own.Keep(_game.DiscId, kind, picture));
            Done = new OwnPictureDone(kind, TookAway: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(OwnPictureTexts.NotKept(ex, _cache.Own.Root));
        }
        finally
        {
            IsKeeping = false;
        }

        if (Done is not null)
        {
            Closes?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task TakeAwayAsync()
    {
        IsKeeping = true;
        try
        {
            var kind = _kind.Kind;
            await Task.Run(() => _cache.Own.TakeAway(_game.DiscId, kind));
            Done = new OwnPictureDone(kind, TookAway: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(OwnPictureTexts.NotTakenAway(ex));
        }
        finally
        {
            IsKeeping = false;
        }

        if (Done is not null)
        {
            Closes?.Invoke(this, EventArgs.Empty);
        }
    }

    private PictureShape Shape => _picture is null ? PictureShape.Same : OwnPicture.ShapeOf(_picture, _kind.Kind);

    private void Say(string note, bool isError = false) => (Note, NoteIsError) = (note, isError);

    private void Say((string Headline, string Detail) news) => Say(news.Headline + ". " + news.Detail, isError: true);

    private void NowChanged()
    {
        OnPropertyChanged(nameof(NowPicture));
        OnPropertyChanged(nameof(NowText));
        OnPropertyChanged(nameof(NowSpoken));
    }

    private void Changed()
    {
        NowChanged();
        OnPropertyChanged(nameof(NewPicture));
        OnPropertyChanged(nameof(NewText));
        OnPropertyChanged(nameof(NewSpoken));
        OnPropertyChanged(nameof(HasShow));
        OnPropertyChanged(nameof(StartLabel));
        OnPropertyChanged(nameof(EndLabel));
        OnPropertyChanged(nameof(Show));
        Tell();
    }

    private void Tell()
    {
        OnPropertyChanged(nameof(CanChoose));
        OnPropertyChanged(nameof(CanUse));
        OnPropertyChanged(nameof(CanTakeAway));
        OnPropertyChanged(nameof(ChooseIsDefault));
    }
}

/// <summary>A row of USE IT AS.</summary>
public sealed class PictureKindItem(OplArtKind kind)
{
    public OplArtKind Kind { get; } = kind;

    public string Name { get; } = OwnPictureTexts.Name(kind);

    /// <summary>Where OPL shows it.</summary>
    public string Where { get; } = OwnPictureTexts.Where(kind);

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Name;
}
