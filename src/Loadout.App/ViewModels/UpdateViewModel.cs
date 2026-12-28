using System.Globalization;
using Loadout.Core;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>One release's notes in the update dialog.</summary>
public sealed record NotesSection(string Version, IReadOnlyList<NoteLine> Lines)
{
    // What a screen reader names the item: its words, not the record's.
    public override string ToString() => Version;
}

public enum UpdatePhase
{
    Ready,
    Working,
    Failed,
}

/// <summary>
/// The update dialog: what is new, the start check's setting, and Update now, which downloads the release,
/// checks it and swaps the files. The dialog restarts Loadout once <see cref="UpdateAsync"/> returns true.
/// </summary>
public sealed class UpdateViewModel : ObservableObject, IDisposable
{
    private readonly UpdateInstaller? _installer;
    private readonly string? _cannotUpdate;
    private readonly Func<string?> _waitsFor;
    private readonly OperationLog _log;
    private UpdatePhase _phase = UpdatePhase.Ready;
    private string _status = string.Empty;
    private double _progress;
    private UpdateRun? _run;

    /// <param name="installer">Null when this Loadout can't replace itself; <paramref name="cannotUpdate"/> says why.</param>
    /// <param name="waitsFor">Why the update has to wait: what runs in Loadout, which it must not cut short; null when nothing does.</param>
    public UpdateViewModel(UpdateOffer offer, SettingsViewModel settings, UpdateInstaller? installer, string? cannotUpdate, Func<string?> waitsFor, OperationLog log)
    {
        Offer = offer ?? throw new ArgumentNullException(nameof(offer));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _installer = installer;
        _cannotUpdate = installer is null ? cannotUpdate ?? "This Loadout can't replace itself." : null;
        _waitsFor = waitsFor ?? throw new ArgumentNullException(nameof(waitsFor));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Notes = offer.Newer.Select(release => new NotesSection(release.Version.ToString(), ReleaseNotesText.Lines(release.Notes))).ToList();
        _status = _cannotUpdate ?? string.Empty;
    }

    /// <summary>
    /// Asked before the download, once nothing stops the update: false keeps Loadout as it is, as when PS2 Setup's changes
    /// not saved would be dropped by the restart and the user keeps them. Null asks nothing.
    /// </summary>
    public Func<bool>? MayRestart { get; init; }

    public UpdateOffer Offer { get; }

    public SettingsViewModel Settings { get; }

    public string Title => "Loadout " + Offer.Version + " is out";

    public string Subtitle => "You have " + ProductInfo.Version + ". Update now downloads it ("
        + (Offer.Download.Size / 1024.0 / 1024.0).ToString("0.0", CultureInfo.InvariantCulture)
        + " MB), checks its signature, and restarts Loadout as the new version. Your settings and games stay as they are.";

    public IReadOnlyList<NotesSection> Notes { get; }

    public string ReleasePage => Offer.Release.PageUrl.AbsoluteUri;

    public UpdatePhase Phase
    {
        get => _phase;
        private set
        {
            if (SetField(ref _phase, value))
            {
                OnPropertyChanged(nameof(IsWorking));
                OnPropertyChanged(nameof(CanUpdate));
                OnPropertyChanged(nameof(StatusIsError));
                OnPropertyChanged(nameof(DismissLabel));
                OnPropertyChanged(nameof(DismissName));
            }
        }
    }

    public bool IsWorking => Phase == UpdatePhase.Working;

    /// <summary>True from the moment the files are being swapped: the dialog can't be closed or cancelled then.</summary>
    public bool IsSwapping => _run?.IsSwapping == true;

    public bool StatusIsError => Phase == UpdatePhase.Failed;

    /// <summary>Progress, or why Update now can't run, or what went wrong.</summary>
    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    /// <summary>0 to 100 while downloading.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetField(ref _progress, value);
    }

    public bool CanUpdate => Phase != UpdatePhase.Working && _installer is not null;

    public string DismissLabel => Phase switch
    {
        UpdatePhase.Working => "_Cancel",
        UpdatePhase.Failed => "_Close",
        _ => "_Later",
    };

    /// <summary>The dismiss button's name for screen readers, without the access key mark.</summary>
    public string DismissName => Loadout.Core.AccessLabel.Spoken(DismissLabel);

    /// <summary>
    /// Stops the update, the check of the signature too: nothing is replaced and nothing restarts after it. False once the files
    /// are being swapped, which can't be stopped.
    /// </summary>
    public bool Cancel()
    {
        var stops = _run?.Cancel() != false;
        if (stops && IsWorking)
        {
            // Windows' check of the signature ends first, unseen.
            Status = "Stopping…";
        }

        return stops;
    }

    public void Dispose() => _run?.Dispose();

    /// <summary>Downloads, checks and swaps in the new version. True when Loadout should now restart.</summary>
    public async Task<bool> UpdateAsync()
    {
        if (_installer is null)
        {
            return false;
        }

        if (_waitsFor() is { } waits)
        {
            Phase = UpdatePhase.Failed;
            Status = waits;
            return false;
        }

        if (!_installer.CanWriteAppFolder())
        {
            Phase = UpdatePhase.Failed;
            Status = "Loadout can't write to its folder (" + _installer.AppFolder + "), so it can't replace itself. Get the new version from its release page.";
            _log.Add("Update to " + Offer.Version + " stopped: Loadout's folder is read-only.");
            return false;
        }

        if (MayRestart?.Invoke() == false)
        {
            return false;
        }

        // Core's run: a Cancel stops it until the swap begins, and what runs in Loadout is looked at again right before that.
        _run?.Dispose();
        var run = _run = new UpdateRun(_installer, _waitsFor);
        Phase = UpdatePhase.Working;
        Progress = 0;
        var total = Offer.Download.Size;
        Status = "Downloading " + Offer.Download.Name + "…";
        _log.Add("Updating to Loadout " + Offer.Version + ": downloading " + Offer.Download.DownloadUrl + ".");
        var progress = new Progress<long>(done =>
        {
            // A report that comes after the end says nothing any more.
            if (total > 0 && IsWorking && Progress < 100)
            {
                Progress = 100.0 * done / total;
                Status = "Downloading… " + Megabytes(done) + " of " + Megabytes(total) + " MB";
            }
        });
        var result = await run.RunAsync(
            Offer,
            step =>
            {
                if (step == UpdateStep.Checking)
                {
                    Progress = 100;
                    Status = "Checking the download's signature…";
                }
                else if (step == UpdateStep.Replacing)
                {
                    Status = "Replacing Loadout's files…";
                }
            },
            progress);
        switch (result.End)
        {
            case UpdateEnd.Replaced:
                _log.Add("Loadout " + Offer.Version + " is in place; restarting.");
                Status = "Restarting Loadout…";
                return true;
            case UpdateEnd.Cancelled:
                Phase = UpdatePhase.Ready;
                Status = "The update was cancelled. Nothing was changed.";
                _log.Add("Update to " + Offer.Version + " cancelled.");
                return false;
            default:
                if (result.Unexpected is { } unexpected)
                {
                    ErrorLog.Write("Update", unexpected);
                }

                Phase = UpdatePhase.Failed;
                Status = result.Why ?? string.Empty;
                _log.Add("Update to " + Offer.Version + " failed: " + result.Why);
                return false;
        }
    }

    private static string Megabytes(long bytes) => (bytes / 1024.0 / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
}
