using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The Logs page: what was done since Loadout started, newest first, and the same as a text to send with a question, without what says whose PC
/// it is (<see cref="LogFile"/>).
/// </summary>
public sealed class LogsViewModel : ObservableObject
{
    private readonly Func<string?> _bayVersion;
    private string _note = string.Empty;
    private string? _saved;

    /// <param name="log">The log.</param>
    /// <param name="bayVersion">The version of the Loadout Bay that answered last; null for none yet.</param>
    public LogsViewModel(OperationLog log, Func<string?>? bayVersion = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        _bayVersion = bayVersion ?? (() => null);
        SaveCommand = new RelayCommand(Save);
        ShowSavedCommand = new RelayCommand(ShowSaved);
        Lines = new ObservableCollection<LogEntry>(log.Entries.Select(line => new LogEntry(line)));
        Lines.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CanSave));
        };

        // Lines come from any thread. One of another thread's is put in later, never waited for: at closing the window waits for a disc copy,
        // which would wait for the window.
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        log.Added += line =>
        {
            if (dispatcher.CheckAccess())
            {
                Lines.Insert(0, new LogEntry(line));
            }
            else
            {
                dispatcher.BeginInvoke(() => Lines.Insert(0, new LogEntry(line)));
            }
        };
    }

    public ObservableCollection<LogEntry> Lines { get; }

    public bool IsEmpty => Lines.Count == 0;

    /// <summary>Save as a file…: Windows' dialog, then the text (<see cref="CopyAll"/>) as a file; off while there is nothing to save.</summary>
    public ICommand SaveCommand { get; }

    public bool CanSave => !IsEmpty;

    /// <summary>File Explorer with that file.</summary>
    public ICommand ShowSavedCommand { get; }

    /// <summary>How the last save went, beside the buttons until the page is left; empty before one.</summary>
    public string Note => _note;

    public bool HasNote => _note.Length > 0;

    /// <summary>The note says why nothing was saved.</summary>
    public bool NoteIsProblem => HasNote && _saved is null;

    public bool CanShowSaved => _saved is not null;

    /// <summary>Shows one of Windows' dialogs, true for its OK. The off-screen checks answer it themselves.</summary>
    internal Func<Microsoft.Win32.SaveFileDialog, bool> ShowDialog { get; set; } = dialog => dialog.ShowDialog() == true;

    /// <summary>What the file holds, for the clipboard too: it is what people paste into a forum.</summary>
    public string CopyAll()
    {
        var (count, errors) = ErrorLog.SinceStart;
        var about = new LogAbout(ProductInfo.Version, _bayVersion(), Environment.OSVersion.Version, DateTimeOffset.Now);
        return LogFile.Text(about, [.. Lines.Select(entry => entry.Line)], errors, count, PcNames.Here());
    }

    /// <summary>Some of the lines, given as the page lists them, newest first: oldest first, as <see cref="CopyAll"/> has them and as they are read.</summary>
    public static string Copy(IEnumerable<LogEntry> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return LogFile.Lines(lines.Reverse().Select(entry => entry.Line), PcNames.Here());
    }

    /// <summary>The page is left: the note of a save was read by then.</summary>
    internal void Left() => SetNote(string.Empty, null);

    private void Save()
    {
        if (!CanSave)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save the log",
            FileName = LogFile.Name(DateTimeOffset.Now),
            Filter = "Text files (*.txt)|*.txt",
            InitialDirectory = DialogFolder.Of(UserFolders.Documents),
        };
        if (!ShowDialog(dialog))
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, CopyAll());
            SetNote(LogFile.Saved(dialog.FileName), dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetNote(LogFile.NotSaved(ex.Message), null);
        }
    }

    private void ShowSaved()
    {
        if (_saved is { } file)
        {
            _ = ShellFolder.ShowFilesAsync([file]);
        }
    }

    private void SetNote(string note, string? saved)
    {
        (_note, _saved) = (note, saved);
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasNote));
        OnPropertyChanged(nameof(NoteIsProblem));
        OnPropertyChanged(nameof(CanShowSaved));
    }

    /// <summary>The page header's summary, such as "24 ENTRIES".</summary>
    public string Summary => Lines.Count switch
    {
        0 => "",
        1 => "1 ENTRY",
        _ => Lines.Count.ToString(CultureInfo.InvariantCulture) + " ENTRIES",
    };
}

/// <summary>
/// One line in Logs. A class, not a string, so two lines with the same text are still two items
/// to select and copy.
/// </summary>
public sealed class LogEntry(LoggedLine line)
{
    public LoggedLine Line { get; } = line;

    public string Text => Line.Text;

    /// <summary>When it was made, the row's tooltip.</summary>
    public string Time => string.Create(CultureInfo.InvariantCulture, $"{Line.At:d MMM yyyy, HH:mm:ss}");

    public override string ToString() => Text;
}
