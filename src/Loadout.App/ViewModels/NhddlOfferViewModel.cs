using System.IO;
using System.Security.Cryptography;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>Where NHDDL and Neutrino come from: their GitHub releases, as the window wires it.</summary>
public sealed record NhddlSource(
    Func<CancellationToken, Task<NhddlRelease>> Latest,
    Func<NhddlRelease, CancellationToken, Task<NhddlPackage>> Download);

/// <summary>
/// The line under the target picker for a drive set up for NHDDL (alone or with OPL): when Neutrino isn't on it,
/// "Get NHDDL and Neutrino…"; when Loadout knows newer ones are out (it reads NHDDL's latest release once a run, while
/// the update check is on), "Update…". Choosing NHDDL for a drive without Neutrino asks at once. Acting downloads the
/// pair, checks it against GitHub's SHA-256s, copies it onto the drive (<see cref="NhddlDriveInstaller"/>) and
/// remembers the files' SHA-256s; files Loadout didn't put there are replaced only after a question.
/// </summary>
public sealed class NhddlOfferViewModel : ObservableObject
{
    private readonly TargetPicker _target;
    private readonly NhddlSource _source;
    private readonly LoaderFileStore _files;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<bool> _online;
    private readonly OperationLog _log;
    private readonly Action<Action> _later;
    private NhddlRelease? _latest;
    private bool _fetching;
    private NhddlOffer _offer = NhddlOffer.None;
    private string? _busy;
    private string? _note;
    private string? _noteKey;
    private bool _noteCopied;

    /// <param name="online">True while Loadout may ask GitHub by itself (Settings' update check).</param>
    public NhddlOfferViewModel(
        TargetPicker target,
        DriveSetups setups,
        NhddlSource source,
        LoaderFileStore files,
        Func<Question, bool> confirm,
        Func<bool> online,
        OperationLog log,
        Action<Action> later)
    {
        ArgumentNullException.ThrowIfNull(setups);
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _online = online ?? throw new ArgumentNullException(nameof(online));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _later = later ?? throw new ArgumentNullException(nameof(later));
        GetCommand = new AsyncRelayCommand(() => _target.Drive is { } drive && _target.Selected.Setup is { } setup ? GetAsync(drive, setup, _offer) : Task.CompletedTask);
        _target.Changed += (_, _) => Read();
        setups.Saved += (_, saved) => OnSaved(saved);
        Read();
    }

    /// <summary>What the line says: the work going on, or the offer; empty when there is none.</summary>
    public string Text => _busy ?? _offer.Text;

    public bool HasText => Text.Length > 0;

    /// <summary>How the last download went, for the picked drive.</summary>
    public string? Note => _noteKey == _target.Drive?.Key ? _note : null;

    public bool HasNote => Note is not null;

    /// <summary>True after NHDDL and Neutrino were copied to the picked drive: the note offers to eject it.</summary>
    public bool OffersEject => HasNote && _noteCopied;

    public string EjectLabel => _target.Drive is { } drive ? "Eject " + drive.Letter : string.Empty;

    /// <summary>True while NHDDL and Neutrino are being downloaded or copied.</summary>
    public bool IsBusy => _busy is not null;

    /// <summary>The root of the drive they are got for; empty before the first.</summary>
    public string WorkingRoot { get; private set; } = string.Empty;

    public string ActionLabel => _offer.Kind == NhddlOfferKind.Update ? "Update…" : "Get NHDDL and Neutrino…";

    public bool CanAct => _busy is null && _offer.Kind != NhddlOfferKind.None && (_target.Drive is not { } drive || DriveHeld?.Invoke(drive) is null);

    /// <summary>Why nothing may be copied to a drive now, as "it is being ejected"; null when it may.</summary>
    public Func<DriveTarget, string?>? DriveHeld { get; set; }

    /// <summary>Tells the button to ask again: a drive began or ended being prepared or ejected.</summary>
    public void DriveHeldChanged() => OnPropertyChanged(nameof(CanAct));

    public ICommand GetCommand { get; }

    /// <summary>Reads the picked drive again (after a pick, a change of setup, or an install).</summary>
    public void Read()
    {
        var offer = NhddlOffer.None;
        if (_target.Drive is { IsReadableByPs2: true } drive && _target.Selected.Setup is { Loader: not DriveLoader.Opl } setup)
        {
            try
            {
                offer = NhddlOffer.For(setup, NhddlOnDrive.Read(drive.Root), _latest, VersionOf);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                offer = NhddlOffer.None;
            }

            if (_latest is null && !_fetching && _online())
            {
                _ = FetchLatestAsync();
            }
        }

        _offer = offer;
        Notify();
    }

    private LoaderVersion? VersionOf(string sha256)
    {
        try
        {
            return _files.VersionOf(sha256);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            return null;
        }
    }

    // Choosing NHDDL for a drive that has no Neutrino asks at once, once the question that chose it has closed.
    private void OnSaved(DriveSetupSaved saved)
    {
        if (saved.After.Loader == DriveLoader.Opl || saved.Before is { Loader: not DriveLoader.Opl })
        {
            return;
        }

        _later(() =>
        {
            if (_busy is not null || _target.Drives.FirstOrDefault(drive => drive.Key == saved.After.Key) is not { IsReadableByPs2: true } drive)
            {
                return;
            }

            NhddlOnDrive onDrive;
            try
            {
                onDrive = NhddlOnDrive.Read(drive.Root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            var offer = NhddlOffer.For(saved.After, onDrive, _latest, VersionOf);
            if (offer.Kind != NhddlOfferKind.Missing)
            {
                return;
            }

            var where = drive.Name + " (" + drive.Letter + ")";
            var ask = new Question(
                "Get NHDDL and Neutrino?",
                (onDrive.NhddlElf is null
                    ? "NHDDL lists the games on " + where + " and starts them with Neutrino, and neither is on the drive."
                    : "NHDDL starts games with Neutrino, which isn't on " + where + ".")
                + " Loadout can download the latest NHDDL and the Neutrino it comes with from their GitHub releases (pcm720/nhddl and rickgaiser/neutrino), check them, and copy them onto the drive: about 1 MB. Not needed if your PS2 starts them from its memory card.",
                "_Download and copy",
                "_Not now");
            if (_confirm(ask))
            {
                _ = GetAsync(drive, saved.After, offer);
            }
        });
    }

    private async Task FetchLatestAsync()
    {
        _fetching = true;
        try
        {
            _latest = await _source.Latest(CancellationToken.None).ConfigureAwait(true);
        }
        catch (GitHubDownloadException ex)
        {
            _log.Add("NHDDL's latest release could not be read: " + ex.Message);
        }
        finally
        {
            _fetching = false;
        }

        if (_latest is not null)
        {
            Read();
        }
    }

    private async Task GetAsync(DriveTarget drive, DriveSetup setup, NhddlOffer offer)
    {
        if (_busy is not null || offer.Kind == NhddlOfferKind.None)
        {
            return;
        }

        var where = drive.Name + " (" + drive.Letter + ")";
        if (offer.ReplacesOthers && !_confirm(new Question(
                "Replace NHDDL and Neutrino?",
                "The NHDDL or Neutrino on " + where + " wasn't put there by Loadout. Getting the latest ones writes over their files, Neutrino's settings in its config folder included.",
                "_Replace them",
                "Cancel",
                QuestionKind.Warn)))
        {
            return;
        }

        _noteKey = drive.Key;
        _note = null;
        _noteCopied = false;
        if (DriveHeld?.Invoke(drive) is { } held)
        {
            _note = "NHDDL and Neutrino were not copied to " + where + ": " + held + ".";
            _log.Add(_note);
            Notify();
            return;
        }

        WorkingRoot = drive.Root;
        try
        {
            Busy("Reading NHDDL's latest release on GitHub…");
            var latest = _latest ?? await _source.Latest(CancellationToken.None).ConfigureAwait(true);
            _latest = latest;
            Busy("Downloading " + latest.Describe() + " from GitHub…");
            var package = await _source.Download(latest, CancellationToken.None).ConfigureAwait(true);
            Busy("Copying " + latest.Describe() + " to " + where + "…");
            var written = await Task.Run(() => NhddlDriveInstaller.Install(drive.Root, setup, package)).ConfigureAwait(true);
            Remember(package);
            _note = latest.Describe() + " are on " + where + ": " + NhddlOnDrive.ElfName(setup.Device)
                + (setup.Loader == DriveLoader.Both ? " (also under OPL's Apps)" : string.Empty) + " and its neutrino folder.";
            _log.Add(latest.Describe() + " were downloaded from GitHub, checked, and copied to " + where + ": " + written.Count + " files.");
            _noteCopied = true;
        }
        catch (GitHubDownloadException ex)
        {
            _note = "NHDDL and Neutrino were not copied: " + ex.Message;
            _log.Add(_note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _note = "NHDDL and Neutrino could not be copied to " + where + ": " + ex.Message.TrimEnd();
            _log.Add(_note);
        }
        finally
        {
            _busy = null;
            Read();
        }
    }

    private void Remember(NhddlPackage package)
    {
        try
        {
            _files.Remember(Convert.ToHexStringLower(SHA256.HashData(package.NhddlElf)), "nhddl", package.Release.Nhddl);
            if (package.Neutrino.FirstOrDefault(entry => !entry.IsDirectory && entry.Name.Equals("neutrino.elf", StringComparison.OrdinalIgnoreCase)) is { } neutrino)
            {
                _files.Remember(Convert.ToHexStringLower(SHA256.HashData(neutrino.Data)), "neutrino", package.Release.Neutrino);
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Add("Which NHDDL and Neutrino Loadout copied could not be remembered: " + ex.Message);
        }
    }

    private void Busy(string text)
    {
        _busy = text;
        Notify();
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(HasText));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasNote));
        OnPropertyChanged(nameof(OffersEject));
        OnPropertyChanged(nameof(EjectLabel));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ActionLabel));
        OnPropertyChanged(nameof(CanAct));
    }
}
