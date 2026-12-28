namespace Loadout.Apps;

/// <summary>
/// What an action of the Apps page has changed on the PS2 so far, noted as each change is made (the app's folder made,
/// each file written or put back, previous versions deleted to make room, Loadout Bay put on the hard disk or added to a
/// launcher), so that a failure says what changed, or may have where a reply never came, and "Nothing on the PS2
/// changed" only when nothing did.
/// <see cref="AppName"/> names the app the action is about.
/// </summary>
public sealed class AppChanges(string appName)
{
    private const string NothingChanged = "Nothing on the PS2 changed.";

    private readonly List<string> _backupsOf = [];
    private readonly List<string> _backupsPerhaps = [];
    private readonly List<BayEntryFile> _entries = [];
    private readonly List<BayEntryFile> _entriesPerhaps = [];
    private int _written;
    private int _replaced;
    private int _restored;
    private bool _writingNew;
    private bool _writingReplaced;
    private bool _restoring;
    private bool _folder;
    private bool _mayHaveRemoved;
    private bool _bayOnHardDisk;
    private bool _bayCopyStarted;
    private bool _bayOverOne;
    private bool _entriesComplete;

    public string AppName { get; } = appName ?? throw new ArgumentNullException(nameof(appName));

    /// <summary>True once anything changed on the PS2, or may have.</summary>
    public bool Any =>
        _backupsOf.Count > 0 || _backupsPerhaps.Count > 0 || _entries.Count > 0 || _entriesPerhaps.Count > 0 || AppTouched || _folder || _bayOnHardDisk
        || _bayCopyStarted;

    /// <summary>True once a file of the app itself was written, replaced or put back, or may have been.</summary>
    public bool AppTouched => _written > 0 || _replaced > 0 || _restored > 0 || _writingNew || _writingReplaced || _restoring || _mayHaveRemoved;

    /// <summary>The app's own folder was asked for, as a new app's is before its files: it may be made from then on.</summary>
    public void FolderMade() => _folder = true;

    /// <summary>
    /// One of the app's files is being made the new one (<paramref name="replaced"/> when it replaces a file): until
    /// <see cref="FileWritten"/> it may have been written, as Loadout Bay may make it although its reply never comes.
    /// </summary>
    public void FileWriting(bool replaced)
    {
        if (replaced)
        {
            _writingReplaced = true;
        }
        else
        {
            _writingNew = true;
        }
    }

    /// <summary>One of the app's files was written: a new one, or one that replaced a file whose old copy Loadout Bay kept.</summary>
    public void FileWritten(bool replaced)
    {
        if (replaced)
        {
            _writingReplaced = false;
            _replaced++;
        }
        else
        {
            _writingNew = false;
            _written++;
        }
    }

    /// <summary>One of the app's files is being put back: until <see cref="FileRestored"/> it may have been.</summary>
    public void FileRestoring() => _restoring = true;

    /// <summary>One of the app's files was put back from its previous version, the one it replaced kept.</summary>
    public void FileRestored()
    {
        _restoring = false;
        _restored++;
    }

    /// <summary>The app's removal was sent: part of it may be deleted even when the reply says it failed.</summary>
    public void MayHaveRemoved() => _mayHaveRemoved = true;

    /// <summary>A previous version of <paramref name="owner"/> was deleted for good, to make room.</summary>
    public void BackupDeleted(string owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _backupsPerhaps.Remove(owner);
        if (!_backupsOf.Contains(owner, StringComparer.Ordinal))
        {
            _backupsOf.Add(owner);
        }
    }

    /// <summary>
    /// A previous version of <paramref name="owner"/> is being deleted: until <see cref="BackupDeleted"/> it may have been
    /// deleted, as a delete whose reply never comes may still be made.
    /// </summary>
    public void BackupDeleting(string owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!_backupsOf.Contains(owner, StringComparer.Ordinal) && !_backupsPerhaps.Contains(owner, StringComparer.Ordinal))
        {
            _backupsPerhaps.Add(owner);
        }
    }

    /// <summary>
    /// Loadout Bay's copy was sent to the hard disk: <paramref name="done"/> when all of it arrived. <paramref name="overOne"/> where one is saved there, which
    /// it replaces only once it is whole.
    /// </summary>
    public void BayPutOnHardDisk(bool done, bool overOne = false)
    {
        if (done)
        {
            _bayOnHardDisk = true;
        }
        else
        {
            (_bayCopyStarted, _bayOverOne) = (true, overOne);
        }
    }

    /// <summary>
    /// Settings files that start Loadout Bay now (<see cref="BayEntryFile.Added"/>); <paramref name="complete"/> when every
    /// file the launchers read has the entry, so Loadout Bay is in their menus. <paramref name="perhaps"/> are files whose
    /// change was sent but never confirmed (<see cref="BayEntryResult.Perhaps"/>): each may start Loadout Bay now.
    /// </summary>
    public void EntriesAdded(IReadOnlyList<BayEntryFile> files, bool complete, IReadOnlyList<BayEntryFile>? perhaps = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        _entries.AddRange(files.Where(file => file.Added));
        _entriesPerhaps.AddRange(perhaps ?? []);
        _entriesComplete = complete;
    }

    /// <summary>What changed, in plain sentences, or "Nothing on the PS2 changed."</summary>
    public string Describe()
    {
        if (!Any)
        {
            return NothingChanged;
        }

        var said = new List<string>();
        var launchers = _entries.Select(file => file.Launcher).Distinct().ToList();
        var buttons = launchers.Count > 0 && launchers.All(name => name == "PS2BBL");
        var menus = "in " + string.Join(" and ", launchers.Select(name => name + "'s")) + (launchers.Count == 1 ? " menu" : " menus");
        if (_entries.Count > 0 && _entriesComplete)
        {
            said.Add((_bayOnHardDisk, buttons) switch
            {
                (true, false) => "Loadout Bay is on the hard disk and " + menus + " now.",
                (true, true) => "Loadout Bay is on the hard disk now, and PS2BBL starts it when you hold " + KeyOf(_entries[0]) + ".",
                (false, false) => "Loadout Bay is " + menus + " now.",
                (false, true) => "PS2BBL starts Loadout Bay now when you hold " + KeyOf(_entries[0]) + ".",
            });
        }
        else
        {
            if (_bayOnHardDisk)
            {
                said.Add("Loadout Bay is on the hard disk now.");
            }

            said.AddRange(_entries.Select(file =>
                LauncherConfigs.FileName(file.ConfigPath) + " " + LauncherConfigs.Place(file.ConfigPath) + " starts Loadout Bay now; the old one is kept."));
        }

        said.AddRange(_entriesPerhaps.Select(file =>
            LauncherConfigs.FileName(file.ConfigPath) + " " + LauncherConfigs.Place(file.ConfigPath) + " may start Loadout Bay now; the old one is kept."));

        if (_bayCopyStarted && !_bayOnHardDisk)
        {
            said.Add(_bayOverOne
                ? "The Loadout Bay saved there is whole and still starts. " + AppsPage.SaveBay + " tries again."
                : "Loadout Bay's copy on the hard disk may be unfinished; Put on the hard disk… again replaces it.");
        }

        said.AddRange(Previous(_backupsOf, "was", "were"));
        said.AddRange(Previous(_backupsPerhaps, "may have been", "may have been"));

        if (_replaced > 0)
        {
            said.Add("Some of " + AppName + "'s files were replaced; Restore previous version puts them back.");
        }
        else if (_writingReplaced)
        {
            said.Add("Some of " + AppName + "'s files may have been replaced; Restore previous version puts them back.");
        }
        else if (_written > 0)
        {
            said.Add("Part of " + AppName + " was written; installing it again finishes it.");
        }
        else if (_writingNew)
        {
            said.Add("Some of " + AppName + "'s files may have been written; installing it again finishes it.");
        }
        else if (_folder)
        {
            said.Add("An empty folder for " + AppName + " may be left in OPL's Apps; installing it again uses it.");
        }

        if (_restored > 0)
        {
            said.Add("Some of " + AppName + "'s files were put back, each with the one it replaced kept.");
        }
        else if (_restoring)
        {
            said.Add("Some of " + AppName + "'s files may have been put back, each with the one it replaced kept.");
        }

        if (_mayHaveRemoved)
        {
            said.Add("Some of " + AppName + " may be deleted already; the list shows what is left.");
        }

        return string.Join(" ", said);
    }

    /// <summary>
    /// The detail of an action that stopped for <paramref name="reason"/>: why, then what changed before it did, or that
    /// nothing did. An update (<paramref name="update"/>) that made Loadout Bay's steps but left the app untouched says
    /// what was done first and ends with "The old OPL is as it was.", as its headline says the app wasn't updated.
    /// </summary>
    public string Stopped(string reason, bool update = false)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var why = reason.Trim();
        return update && Any && !AppTouched
            ? Sentences(Describe(), why, "The old " + AppName + " is as it was.")
            : Sentences(why, Describe());
    }

    /// <summary>
    /// The detail of an action that was cancelled: "Nothing on the PS2 changed." when nothing did, else that it was
    /// cancelled and what changed before (<see cref="Stopped"/>).
    /// </summary>
    public string Cancelled(bool update = false) =>
        !Any ? NothingChanged : Stopped(update && !AppTouched ? "The update was cancelled." : "It was cancelled.", update);

    // "OPL's previous version was deleted to make room.", or "The previous versions of OPL and NHDDL were deleted to
    // make room."
    private static IEnumerable<string> Previous(List<string> owners, string one, string several)
    {
        if (owners.Count == 1)
        {
            yield return owners[0] + "'s previous version " + one + " deleted to make room.";
        }
        else if (owners.Count > 1)
        {
            yield return "The previous versions of " + string.Join(", ", owners.Take(owners.Count - 1)) + " and " + owners[^1] + " " + several + " deleted to make room.";
        }
    }

    private static string Sentences(params string[] parts) => string.Join(" ", parts.Where(part => part.Length > 0));

    // PS2BBL's button from where its entry is ("hold L2 while the PS2 starts").
    private static string KeyOf(BayEntryFile file)
    {
        var words = file.Where.Split(' ');
        return words.Length > 1 ? words[1] : file.Where;
    }
}
