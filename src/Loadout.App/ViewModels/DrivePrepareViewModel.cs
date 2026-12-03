using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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
/// for plugged-in drives. The question names the drive, its size and what is erased, and takes the file system and
/// the label; Windows then asks for permission, and a Loadout with admin rights does the work (<see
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
    private string? _busy;
    private string? _note;
    private string? _noteKey;
    private bool _noteWarns;

    public DrivePrepareViewModel(
        TargetPicker target,
        DriveSetups setups,
        Func<Question, QuestionAnswer?> answer,
        Func<PrepareRequest, IProgress<string>, Task<PrepareResult>> run,
        OperationLog log,
        bool allowVirtual)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _setups = setups ?? throw new ArgumentNullException(nameof(setups));
        _answer = answer ?? throw new ArgumentNullException(nameof(answer));
        _run = run ?? throw new ArgumentNullException(nameof(run));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _allowVirtual = allowVirtual;
        PrepareCommand = new AsyncRelayCommand(() => _target.Drive is { } drive ? PrepareAsync(drive) : Task.CompletedTask);
        _target.Changed += (_, _) => Notify();
    }

    /// <summary>True while the picked drive is a real drive and nothing is being prepared.</summary>
    public bool CanPrepare => _busy is null && _target.Drive is { Kind: not DriveKind.Simulated };

    public ICommand PrepareCommand { get; }

    public bool IsBusy => _busy is not null;

    /// <summary>The step going on, or how the last run for the picked drive ended.</summary>
    public string Text => _busy ?? (_noteKey is not null && (_noteKey == _target.Drive?.Key || _noteKey == _target.Drive?.Root) ? _note ?? string.Empty : string.Empty);

    public bool HasText => Text.Length > 0;

    public bool TextWarns => _busy is null && _noteWarns;

    /// <summary>Asks, then prepares the drive (from the picker's link or a Settings row).</summary>
    public async Task PrepareAsync(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        if (_busy is not null || drive.Kind == DriveKind.Simulated)
        {
            return;
        }

        var where = drive.Name + " (" + drive.Letter + ")";
        if (WindowsDiskPreparer.DiskNumberOf(drive.Letter) is not { } disk)
        {
            Show(drive.Root, where + " was not prepared: Windows didn't say which disk it is. Unplug it, plug it in again, and try again.", warns: true);
            return;
        }

        var answer = _answer(Question(drive, where));
        if (answer is null)
        {
            return;
        }

        var fileSystem = answer.Option == 1 ? PreparedFileSystem.Fat32 : PreparedFileSystem.ExFat;
        var label = DiskLayout.CleanLabel(fileSystem, answer.Text);
        var request = new PrepareRequest(drive.Letter, disk, drive.VolumeSerial, fileSystem, label, _allowVirtual);
        var setup = _setups.Get(drive.Key);
        _noteKey = drive.Root;
        _note = null;
        Busy("Preparing " + where + ": Windows asks for permission…");
        PrepareResult result;
        try
        {
            result = await _run(request, new Progress<string>(step => Busy("Preparing " + where + ": " + Lower(step) + "…"))).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            result = new PrepareResult(null, ex.Message, true);
        }

        _busy = null;
        if (!result.Succeeded)
        {
            Show(drive.Root, where + " was not prepared: " + result.Message, warns: true);
            _log.Add(where + " was not prepared: " + result.Message);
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
            _target.Pick(prepared.Key);
        }
        else
        {
            Show(result.Root!, done, warns: false);
        }

        Notify();
    }

    private static Question Question(DriveTarget drive, string where)
    {
        var games = 0;
        var files = 0;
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

        if (drive.FileSystem.Length > 0)
        {
            files = CountFiles(drive.Root);
        }

        var size = drive.TotalBytes > 0 ? ", " + BackupViewModel.Size(drive.TotalBytes) : string.Empty;
        var erased = files == 0
            ? "It holds no files now."
            : "Everything on it is erased: " + (games > 0 ? Count(games, "game") + " and " + Count(Math.Max(files - games, 0), "other file") : Count(files, "file")) + ".";
        var label = drive.Label.Length > 0 ? drive.Label : "PS2";
        return new Question(
            "Prepare " + where + " for the PS2?",
            where + size + ", gets one partition, formatted as chosen below, as OPL and NHDDL read it. " + erased
                + " Windows asks for permission first, as erasing a drive needs it.",
            "_Erase and prepare",
            "Cancel",
            QuestionKind.Warn,
            Destructive: true,
            Picker: new QuestionPicker(
                "FILE SYSTEM",
                ["exFAT (recommended)", "FAT32"],
                0,
                option => option == 0
                    ? new QuestionView([], "OPL 1.2 and NHDDL read exFAT, and games over 4 GB fit as they are. Older launchers can't open it, such as the wLaunchELF that comes with FreeMcBoot and Free HDBoot: start OPL or NHDDL from the memory card or hard disk, use a newer wLaunchELF, or choose FAT32.", false, true)
                    : new QuestionView([], "Every OPL reads FAT32, but it holds no file over 4 GB: a bigger game has to be split or compressed for OPL, and NHDDL can't start it. Its label is in upper case.", true, true)),
            Text: new QuestionText("LABEL", label.Length > 11 ? label[..11] : label, 11));
    }

    private static int CountFiles(string root)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
            return Directory.EnumerateFiles(root, "*", options).Take(1_000_000).Count();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string Count(int count, string what) =>
        count.ToString("N0", CultureInfo.CurrentCulture) + " " + what + (count == 1 ? string.Empty : "s");

    private static string Lower(string step) => step.Length == 0 ? step : char.ToLowerInvariant(step[0]) + step[1..];

    private void Show(string key, string text, bool warns)
    {
        _noteKey = key;
        _note = text;
        _noteWarns = warns;
        _busy = null;
        Notify();
    }

    private void Busy(string text)
    {
        _busy = text;
        Notify();
    }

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
            catch (IOException)
            {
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
        catch (IOException)
        {
            return [];
        }
    }
}
