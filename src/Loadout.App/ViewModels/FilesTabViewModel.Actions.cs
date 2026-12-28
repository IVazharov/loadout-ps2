using System.IO;
using Loadout.Drives;
using Loadout.Files;

namespace Loadout.App;

/// <summary>What the Files tab's buttons, menus and keys do, with Windows' dialogs for the files and folders on this PC.</summary>
public sealed partial class FilesTabViewModel
{
    // Where the folder a copy went to last is kept (UiStateStore).
    private const string CopiedToKey = "files.copiedTo";

    /// <summary>Asks for a folder on this PC: the dialog's title and the folder it starts in; null for Cancel. The off-screen checks answer it themselves.</summary>
    internal Func<string, string, string?> PickFolder { get; set; } = (title, start) =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, InitialDirectory = start };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };

    /// <summary>Asks for files on this PC, or folders with true, several at once; null for Cancel.</summary>
    internal Func<string, bool, IReadOnlyList<string>?> PickToAdd { get; set; } = (title, folders) =>
    {
        if (folders)
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = title, Multiselect = true };
            return folder.ShowDialog() == true ? folder.FolderNames : null;
        }

        var file = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = "All files|*.*", Multiselect = true, CheckFileExists = true };
        return file.ShowDialog() == true ? file.FileNames : null;
    };

    /// <summary>Puts a text on the clipboard; false where another program holds it. The off-screen checks answer it themselves.</summary>
    internal Func<string, bool> PutOnClipboard { get; set; } = text =>
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    };

    private void RemovePartition(Place? place)
    {
        if (place is { Kind: PlaceKind.Partition })
        {
            Press(_jobs.RemovePartitionAsync(place));
        }
    }

    private void Run(FileCommand command) => Run(command, _files.ShownRow?.Place);

    // place is the partition a row's own menu is of, whatever is shown.
    private void Run(FileCommand command, Place? place)
    {
        switch (command)
        {
            case FileCommand.Open when _files.Pane.Rows.FirstOrDefault(row => Selected.Count == 1 && row.Name == Selected[0]) is { } row:
                _files.Open(row);
                break;
            case FileCommand.CopyToPc:
                Press(_jobs.CopyToPcAsync(FolderToCopyTo));
                break;
            case FileCommand.AddFiles or FileCommand.AddFolder:
                Press(_jobs.AddAsync(into => Asleep(() => PickToAdd(FilesTexts.ChooseToAdd(into, command == FileCommand.AddFolder), command == FileCommand.AddFolder))));
                break;
            case FileCommand.NewFolder:
                Press(_jobs.NewFolderAsync());
                break;
            case FileCommand.Rename:
                Press(_jobs.RenameAsync());
                break;
            case FileCommand.Restore:
                Press(_jobs.RestoreVersionAsync());
                break;
            case FileCommand.Delete:
                Press(_jobs.DeleteAsync());
                break;
            case FileCommand.MakePartition:
                Press(_jobs.MakePartitionAsync());
                break;
            case FileCommand.RemovePartition:
                RemovePartition(place);
                break;
            case FileCommand.ChangeOplSize:
                ChangeOplSize();
                break;
            case FileCommand.SwitchOpl when place is { Kind: PlaceKind.Partition }:
                Press(_jobs.SwitchOplAsync(place.Name));
                break;
            case FileCommand.FinishOpl:
                Press(_jobs.FinishOplAsync());
                break;
            case FileCommand.CopyPath when _files.SelectedPath is { } copied && Ps2PathText.Of(copied) is { } text:
                Say(PutOnClipboard(text) ? FilesTexts.PathCopied(text) : FilesTexts.PathNotCopied);
                break;
            case FileCommand.AddToMenu when _files.SelectedPath is { } program:
                _setup.AddToStartupMenu(program);
                break;
            case FileCommand.SortByName:
                _files.SortBy(FileColumn.Name);
                break;
            case FileCommand.SortBySize:
                _files.SortBy(FileColumn.Size);
                break;
            case FileCommand.SortByChanged:
                _files.SortBy(FileColumn.Changed);
                break;
        }
    }

    // The folder picked for a copy, the dialog starting in the one of the last copy, or the first time in that of the files backups, which is
    // made for it, and goes again where nothing was picked and nothing is in it.
    private string? FolderToCopyTo(string title)
    {
        var (start, made) = (Kept() ?? _services.FilesFolder(), false);
        if (!Volumes.OnAServer(start) && !Directory.Exists(start))
        {
            start = _services.FilesFolder();
            try
            {
                if (!Volumes.OnAServer(start) && FolderHeld?.Invoke(start) is null)
                {
                    made = !Directory.Exists(start);
                    Directory.CreateDirectory(start);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Windows then starts where it likes.
                made = false;
            }
        }

        var picked = Asleep(() => PickFolder(title, DialogFolder.Of(start)));
        if (picked is null)
        {
            if (made)
            {
                Forget(start);
            }

            return null;
        }

        // Asked once it is picked, and before it is kept as the last one: the dialog may have been open for long.
        if (FolderHeld?.Invoke(picked) is { } held)
        {
            // The job ends without news of its own, and this shows then.
            Say(FilesTexts.FolderDriveBusy(held));
            return null;
        }

        _copiesTo = picked;
        try
        {
            _services.UiState?.Set(CopiedToKey, picked);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            // The next copy starts where this one did.
        }

        return picked;
    }

    /// <summary>
    /// The files backups folder was changed in Settings: a copy that last went to the one before, which is only where the dialog first starts,
    /// starts in the new one.
    /// </summary>
    internal void FilesFolderChanged(string before)
    {
        if (Kept() is { } kept && string.Equals(Path.TrimEndingDirectorySeparator(kept), Path.TrimEndingDirectorySeparator(before), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                _services.UiState?.Set(CopiedToKey, _services.FilesFolder());
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                // The next copy starts where the last one went.
            }
        }
    }

    // While Windows' dialog waits for a person, the PC may go to sleep, as at a question.
    private static T Asleep<T>(Func<T> pick)
    {
        PcAwake.LetGo();
        try
        {
            return pick();
        }
        finally
        {
            PcAwake.Keep();
        }
    }

    private string? Kept()
    {
        try
        {
            return _services.UiState?.Get(CopiedToKey);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            return null;
        }
    }

    private static void Forget(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Something is in it.
        }
    }
}
