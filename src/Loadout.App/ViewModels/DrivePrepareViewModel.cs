using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>How a Prepare for PS2 run ended: the drive's root on success, else why not and whether anything changed.</summary>
public sealed record PrepareResult(string? Root, string Message, bool ChangedNothing)
{
    public bool Succeeded => Root is not null;
}

/// <summary>
/// Prepare for PS2: erases a listed drive and gives it one MBR partition, formatted exFAT (chosen first) or FAT32, as
/// OPL and NHDDL read it. Offered by a link beside the target picker for the picked drive and by Settings' Drives rows
/// for plugged-in drives. The question names the drive, its size and what is erased, with the disk's partitions that have
/// no letter, and takes the file system and the label; a disk that holds another volume a person can reach is refused
/// instead, with what to do (<see cref="PrepareCheck"/>). Windows then asks for permission, and a Loadout with admin rights does the work (<see
/// cref="WindowsDiskPreparer"/>) while the line under the picker shows its steps. Formatting changes the volume serial
/// the drive is remembered by, so its setup moves to the new one, and the picker stays on it.
/// </summary>
public sealed class DrivePrepareViewModel : ObservableObject
{
    private readonly TargetPicker _target;
    private readonly DriveSetups _setups;
    private readonly Func<Question, QuestionAnswer?> _answer;
    private readonly Func<PrepareRequest, IProgress<string>, Task<PrepareResult>> _run;
    private readonly OperationLog _log;
    private readonly bool _allowVirtual;
    private readonly Func<DriveTarget, bool> _writing;
    private readonly DiskLook _disks;
    private string? _busy;
    private string? _erasing;
    private string? _note;
    private string? _noteKey;
    private bool _noteWarns;

    // What was picked as a run for another drive ended, one from Settings or from an install's question, and that drive's new key once it is
    // prepared: its line shows until something else is picked or the drive is taken out.
    private (string Pick, string? Ready)? _besides;

    /// <param name="writing">True while something of Loadout writes to the drive, or another drive is being ejected.</param>
    /// <param name="disks">Which disk the drive is on, and what that holds.</param>
    public DrivePrepareViewModel(
        TargetPicker target,
        DriveSetups setups,
        Func<Question, QuestionAnswer?> answer,
        Func<PrepareRequest, IProgress<string>, Task<PrepareResult>> run,
        OperationLog log,
        bool allowVirtual,
        Func<DriveTarget, bool> writing,
        DiskLook disks)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _setups = setups ?? throw new ArgumentNullException(nameof(setups));
        _answer = answer ?? throw new ArgumentNullException(nameof(answer));
        _run = run ?? throw new ArgumentNullException(nameof(run));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _allowVirtual = allowVirtual;
        _writing = writing ?? throw new ArgumentNullException(nameof(writing));
        _disks = disks ?? throw new ArgumentNullException(nameof(disks));
        PrepareCommand = new AsyncRelayCommand(() => _target.Drive is { } drive ? PrepareAsync(drive) : Task.CompletedTask);
        _target.Changed += (_, _) =>
        {
            if (_besides is { } besides && besides.Pick != _target.Selected.Key)
            {
                _besides = null;
            }

            Notify();
        };
        _target.DrivesRead += (_, _) =>
        {
            if (_besides?.Ready is { } ready && !_target.Drives.Any(drive => drive.Key == ready))
            {
                _besides = null;
                OnPropertyChanged(nameof(Text));
                OnPropertyChanged(nameof(HasText));
            }
        };
    }

    /// <summary>True while the picked drive is a real drive, nothing is being prepared and Loadout doesn't write to it.</summary>
    public bool CanPrepare => _busy is null && _target.Drive is { Kind: not DriveKind.Simulated } drive && !_writing(drive);

    public ICommand PrepareCommand { get; }

    public bool IsBusy => _busy is not null;

    /// <summary>
    /// True while this drive is being erased and prepared, from the yes on: nothing may be installed to it. Not while Loadout only
    /// looks at it or asks, as an install that begins then is what Prepare gives way to after the yes.
    /// </summary>
    public bool IsPreparing(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return _erasing == drive.Root;
    }

    /// <summary>The root of the drive being erased and prepared, from the yes on; null while none is.</summary>
    public string? ErasingRoot => _erasing;

    /// <summary>True from the yes on, until the drive is prepared or not; false while Loadout only looks at it.</summary>
    public bool IsErasing => _erasing is not null;

    /// <summary>The root of the drive looked at or being prepared; null while none is.</summary>
    public string? WorkingRoot => _busy is null ? null : _noteKey;

    /// <summary>
    /// The step going on, or how the last run ended: for the picked drive, or for another one, whose name it says, until something else is
    /// picked. Under the picker, and under Settings' Drives, whose rows prepare a drive too.
    /// </summary>
    public string Text => _busy ?? (NoteShows ? _note ?? string.Empty : string.Empty);

    private bool NoteShows => _noteKey is not null
        && (_noteKey == _target.Drive?.Key || _noteKey == _target.Drive?.Root || _besides?.Pick == _target.Selected.Key);

    public bool HasText => Text.Length > 0;

    public bool TextWarns => _busy is null && _noteWarns;

    /// <summary>Asks, then prepares the drive (from the picker's link or a Settings row).</summary>
    /// <param name="writes">
    /// What counts as writing to the drive, when not everything of Loadout's does: an install whose question was answered with Prepare holds the
    /// one place for installs until this ends, so those that wait for the drive write nothing meanwhile.
    /// </param>
    public async Task PrepareAsync(DriveTarget drive, Func<DriveTarget, bool>? writes = null)
    {
        ArgumentNullException.ThrowIfNull(drive);
        writes ??= _writing;
        if (drive.Kind == DriveKind.Simulated)
        {
            return;
        }

        var where = drive.Name + " (" + drive.Letter + ")";
        if (_busy is not null)
        {
            // One at a time. The line shows the other's steps, so this is said in a message; the same drive's own steps say it themselves.
            if (WorkingRoot != drive.Root)
            {
                const string why = "Loadout is preparing another drive.";
                _log.Add(where + " was not prepared: " + why);
                _answer(new Question("Loadout can't prepare " + where + " yet", why + " Prepare this one once that is done. Nothing was changed.", string.Empty, "OK", QuestionKind.Warn));
            }

            return;
        }

        if (writes(drive))
        {
            Refused(drive, where + " was not prepared: Loadout is writing to it. Prepare it once that has finished.");
            return;
        }

        if (drive.IsWriteProtected)
        {
            // Nothing can be erased there: said in place of the question, before Windows is asked for its permission.
            const string said = PrepareCheck.WriteProtected + " Nothing was changed.";
            _answer(new Question("Loadout can't prepare " + where, where + " is " + said, string.Empty, "OK", QuestionKind.Warn));
            Refused(drive, where + " was not prepared: it is " + said);
            return;
        }

        if (_disks.NumberOf(drive.Letter) is not { } disk)
        {
            Refused(drive, where + " was not prepared: Windows didn't say which disk it is. Unplug it, plug it in again, and try again.");
            return;
        }

        // Looked at off the window: a full USB hard disk takes a while to count.
        _noteKey = drive.Root;
        _note = null;
        Busy("Looking at what is on " + where + "…");
        Question question;
        DiskContents? contents;
        string? refusal;
        try
        {
            (contents, refusal, question) = await Task.Run(() =>
            {
                var found = _disks.Contents(disk);
                var why = PrepareCheck.Refusal(found, drive.Letter);
                return (found, why, why is null ? Question(drive, where, found!) : RefusalQuestion(found, drive.Letter, where, why));
            }).ConfigureAwait(true);
        }
        finally
        {
            _busy = null;
            Notify();
        }

        var answer = _answer(question);
        if (refusal is not null)
        {
            Refused(drive, where + " was not prepared: " + refusal + " Nothing was changed.");
            return;
        }

        if (answer is null)
        {
            return;
        }

        // Something may have begun writing there while Loadout looked or the question was open, as an install whose turn came.
        if (writes(drive))
        {
            Refused(drive, where + " was not prepared: Loadout is writing to it. Prepare it once that has finished.");
            return;
        }

        var fileSystem = answer.Option == 1 ? PreparedFileSystem.Fat32 : PreparedFileSystem.ExFat;
        var label = DiskLayout.CleanLabel(fileSystem, answer.Text);
        var request = new PrepareRequest(drive.Letter, disk, drive.VolumeSerial, fileSystem, label, _allowVirtual, contents!.Fingerprint());
        var setup = _setups.Get(drive.Key);
        _noteKey = drive.Root;
        _note = null;
        _erasing = drive.Root;
        Busy("Preparing " + where + (Environment.IsPrivilegedProcess ? "…" : ": Windows may ask for permission…"));
        PrepareResult result;
        try
        {
            result = await _run(request, new Progress<string>(step => Busy("Preparing " + where + ": " + Lower(step) + "…"))).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever it was, the page doesn't stay on its step, which would keep Eject off and an update waiting.
            result = new PrepareResult(null, ex.Message, true);
        }
        finally
        {
            // Whatever went wrong, Prepare, Install and Eject are on again.
            _busy = null;
            _erasing = null;
            Notify();
        }

        // Prepared from an install's question or from Settings, the drive needn't be the one picked: then the picker stays where it is, or
        // what is installed next would go to this drive.
        var picked = _target.Drive?.Root == drive.Root;
        if (!result.Succeeded)
        {
            // The picker stayed on the drive meanwhile: it may be gone, or without a volume.
            _target.Refresh();
            Refused(drive, where + " was not prepared: " + result.Message);
            return;
        }

        _target.Refresh();
        var prepared = _target.Drives.FirstOrDefault(found => string.Equals(found.Root, result.Root, StringComparison.OrdinalIgnoreCase));
        var name = prepared is null ? where : prepared.Name + " (" + prepared.Letter + ")";
        var done = name + " is ready: " + (fileSystem == PreparedFileSystem.Fat32 ? "FAT32" : "exFAT") + ", empty"
            + (prepared is null ? "." : ", " + BackupViewModel.Size(prepared.FreeBytes) + " free.");
        _log.Add(where + " was erased and prepared for the PS2 as " + (fileSystem == PreparedFileSystem.Fat32 ? "FAT32" : "exFAT")
            + (label.Length > 0 ? " labelled " + label : string.Empty) + "; it is now " + name + ".");
        if (prepared is not null)
        {
            // The new volume serial is a new key: the setup moves to it, and the picker stays on the drive.
            if (setup is not null && setup.Key != prepared.Key)
            {
                _setups.Save(setup with { Key = prepared.Key, Name = prepared.Name, TotalBytes = prepared.TotalBytes });
                _setups.Forget(setup.Key);
            }

            _noteKey = prepared.Key;
            _note = done;
            _noteWarns = false;
            if (picked)
            {
                _target.Pick(prepared.Key);
            }

            _besides = picked ? null : (_target.Selected.Key, prepared.Key);
        }
        else
        {
            Show(result.Root!, done, warns: false);
        }

        Notify();
    }

    // The message in place of the question for a disk Prepare must not erase: why, and what to do.
    private static Question RefusalQuestion(DiskContents? contents, string letter, string where, string why) => new(
        "Loadout can't prepare " + where,
        (why + " " + PrepareCheck.WhatToDo(contents, letter)).TrimEnd() + " Nothing was changed.",
        string.Empty,
        "OK",
        QuestionKind.Warn);

    private static Question Question(DriveTarget drive, string where, DiskContents contents)
    {
        var games = 0;
        int? files = null;
        if (drive.IsReadableByPs2)
        {
            try
            {
                games = DriveGameScanner.Scan(drive.Root, CancellationToken.None).Count;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        var cards = 0;
        if (drive.FileSystem.Length > 0)
        {
            files = DriveFileCount.Of(drive.Root);
            cards = Loadout.Cards.DriveCard.CardsOn(drive.Root).Count;
        }

        var label = drive.Label.Length > 0 ? drive.Label : "PS2";
        var typed = label = label.Length > 11 ? label[..11] : label;
        var option = 0;

        // The note says one thing, for the file system and the name together: what the file system is for, or that the name is missing.
        QuestionView Look() =>
            !typed.Any(char.IsLetterOrDigit) ? new QuestionView([], "Type a name for the drive, with at least one letter or number.", true, false)
            : option == 0 ? new QuestionView([], "OPL 1.2 and NHDDL read exFAT, and games over 4 GB fit as they are. Older launchers can't open it, such as the wLaunchELF that comes with FreeMcBoot and Free HDBoot: start OPL or NHDDL from the memory card or hard disk, use a newer wLaunchELF, or choose FAT32.", false, true)
            : new QuestionView([], "Every OPL reads FAT32, but it holds no file over 4 GB: a bigger game has to be split or compressed for OPL, and NHDDL can't start it.", true, true);

        return new Question(
            PrepareCheck.Title(where),
            PrepareCheck.Body(
                contents, games, cards, files, formatted: drive.FileSystem.Length > 0, PrepareCheck.SizeOf(contents, drive.Root, drive.TotalBytes), asks: !Environment.IsPrivilegedProcess),
            "_Erase and prepare",
            "Cancel",
            QuestionKind.Warn,
            Destructive: true,
            Picker: new QuestionPicker(
                "FILE SYSTEM",
                ["exFAT (recommended)", "FAT32"],
                0,
                picked =>
                {
                    option = picked;
                    return Look();
                }),
            Text: new QuestionText("NAME", label, 11)
            {
                Check = name =>
                {
                    typed = name;
                    var view = Look();
                    return new QuestionTextView(view.Note, view.NoteIsWarning, view.CanConfirm, null);
                },
            });
    }

    private static string Lower(string step) => step.Length == 0 ? step : char.ToLowerInvariant(step[0]) + step[1..];

    // Under the picker and Settings' Drives, and on Logs.
    private void Refused(DriveTarget drive, string text)
    {
        Show(drive.Root, text, warns: true);
        _log.Add(text);
    }

    private void Show(string key, string text, bool warns)
    {
        _noteKey = key;
        _note = text;
        _noteWarns = warns;
        _besides = key == _target.Drive?.Root ? null : (_target.Selected.Key, null);
        _busy = null;
        Notify();
    }

    private void Busy(string text)
    {
        _busy = text;
        Notify();
    }

    /// <summary>Tells the link to ask again whether it may act: something started or stopped writing to the drive.</summary>
    public void WritingChanged() => OnPropertyChanged(nameof(CanPrepare));

    private void Notify()
    {
        OnPropertyChanged(nameof(CanPrepare));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(HasText));
        OnPropertyChanged(nameof(TextWarns));
    }
}

/// <summary>
/// Runs Prepare for PS2 in a Loadout that Windows starts with admin rights (it asks the user first): the request on its
/// command line, its steps and result in a file in the user's temp folder, read as they come.
/// </summary>
public static class ElevatedPrepare
{
    public const string ProgressSwitch = "--prepare-progress";

    public static async Task<PrepareResult> RunAsync(PrepareRequest request, IProgress<string> step)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(step);
        var progress = Path.Combine(Path.GetTempPath(), "loadout-prepare-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(progress, string.Empty).ConfigureAwait(true);
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Loadout's own file wasn't found."))
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
                Arguments = string.Join(' ', request.ToArguments().Append(ProgressSwitch).Append(progress).Select(argument => "\"" + argument + "\"")),
            };
            Process? process;
            try
            {
                process = Process.Start(start);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return new PrepareResult(null, "Windows' permission wasn't given, so nothing was changed.", true);
            }

            if (process is null)
            {
                return new PrepareResult(null, "Loadout with admin rights didn't start, so nothing was changed.", true);
            }

            using (process)
            {
                var read = 0;
                PrepareResult? result = null;
                while (true)
                {
                    var exited = process.HasExited;
                    var lines = ReadLines(progress);
                    for (; read < lines.Length; read++)
                    {
                        var parts = lines[read].Split('\t');
                        switch (parts[0])
                        {
                            case "step" when parts.Length > 1:
                                step.Report(parts[1]);
                                break;
                            case "done" when parts.Length > 1:
                                result = new PrepareResult(parts[1], string.Empty, false);
                                break;
                            case "error" when parts.Length > 2:
                                result = new PrepareResult(null, parts[2], parts[1] == "1");
                                break;
                        }
                    }

                    if (exited)
                    {
                        return result ?? new PrepareResult(null, "Loadout with admin rights stopped without saying how it went. Check the drive before using it.", false);
                    }

                    await Task.Delay(250).ConfigureAwait(true);
                }
            }
        }
        finally
        {
            try
            {
                File.Delete(progress);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left in the temp folder: what was done to the drive is told all the same.
            }
        }
    }

    /// <summary>The admin side: does the work and writes its steps and result where the asking Loadout reads them.</summary>
    public static int Elevated(PrepareRequest request, string? progress)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Only a progress file as the asking Loadout names it, in the temp folder: never any file the command line names.
        if (progress is not null
            && (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(progress))?.TrimEnd('\\'), Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(progress).StartsWith("loadout-prepare-", StringComparison.Ordinal)
                || !progress.EndsWith(".txt", StringComparison.Ordinal)
                || !File.Exists(progress)))
        {
            progress = null;
        }

        void Write(string line)
        {
            if (progress is not null)
            {
                File.AppendAllText(progress, line.Replace('\n', ' ').Replace('\r', ' ') + "\n");
            }
        }

        try
        {
            var root = WindowsDiskPreparer.Run(request, step => Write("step\t" + step));
            Write("done\t" + root);
            return 0;
        }
        catch (PrepareException ex)
        {
            Write("error\t" + (ex.ChangedNothing ? "1" : "0") + "\t" + ex.Message);
            return ex.ChangedNothing ? 2 : 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException)
        {
            Write("error\t0\t" + ex.Message + " Check the drive, and prepare it again before using it.");
            return 1;
        }
    }

    private static string[] ReadLines(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            var end = text.LastIndexOf('\n');
            return end < 0 ? [] : text[..end].Split('\n');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
