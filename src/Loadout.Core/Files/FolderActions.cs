using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>A button or menu item of the Files tab.</summary>
public enum FileCommand
{
    Open,
    CopyToPc,

    /// <summary>The button with a menu: <see cref="AddFiles"/> and <see cref="AddFolder"/>.</summary>
    Add,
    AddFiles,
    AddFolder,
    NewFolder,
    Rename,
    Restore,
    Delete,
    SortByName,
    SortBySize,
    SortByChanged,
    MakePartition,
    RemovePartition,

    /// <summary>Of the partition OPL uses: another size, by a move to a new one (<see cref="FilesJobs.ChangeOplSizeAsync"/>).</summary>
    ChangeOplSize,

    /// <summary>Of one it left: OPL uses it again (<see cref="FilesJobs.SwitchOplAsync"/>). The removal of such a one is <see cref="RemovePartition"/>.</summary>
    SwitchOpl,

    /// <summary>What a change of OPL's partition left to do (<see cref="FilesJobs.FinishOplAsync"/>).</summary>
    FinishOpl,

    /// <summary>Copy PS2 path: an item of the rows' menu, with one selected.</summary>
    CopyPath,

    /// <summary>Add to the start-up menu…, of a program.</summary>
    AddToMenu,
}

/// <summary>
/// A button or menu item: its label with its access key, its tooltip while it is on, whether it is on, and why not, which is its
/// tooltip then, the line under a menu item, and the footer's line when its key was pressed; null while it is on.
/// </summary>
public sealed record FileCommandState(FileCommand Command, string Label, string? Tip, bool IsEnabled, string? Reason)
{
    /// <summary>True for a menu item a thin line stands above.</summary>
    public bool StartsGroup { get; init; }

    /// <summary>For Sort by: true for the column the list is sorted by.</summary>
    public bool Checked { get; init; }
}

/// <summary>
/// What the records on this PC say of the earlier versions of the file <paramref name="Name"/> in <paramref name="Folder"/>, and only
/// there; <paramref name="Plan"/> is null for one without any.
/// </summary>
public sealed record KnownVersions(FolderRead Folder, string Name, VersionsPlan? Plan)
{
    /// <summary>Why the records couldn't be read; null where they were.</summary>
    public string? Error { get; init; }

    /// <summary>
    /// Looks for them (<see cref="FileVersions.Of"/>), for the file <see cref="FolderActions.LooksFor"/> names. Reads the records and
    /// looks at each copy: not for the window's thread.
    /// </summary>
    public static KnownVersions Read(FolderRead folder, string name, FilesContext context, PcCopies copies, TransferTime time)
    {
        try
        {
            return new KnownVersions(folder, name, FileVersions.Of(folder, name, context, copies, time));
        }
        catch (PcCopyException ex)
        {
            return new KnownVersions(folder, name, null) { Error = ex.Message };
        }
    }

    // A folder read again is another read: what was found for the last one may not be there.
    internal bool AreOf(FolderRead folder, string name) => Folder == folder && Name == name;
}

/// <summary>
/// The Files tab's toolbar, menus and footer for what is selected in the folder shown (<see cref="FolderPane.Select"/>). All that is off
/// says why, also where no folder is shown (<see cref="NoFolder"/>).
/// </summary>
public sealed record FolderActions
{
    public string Footer { get; private init; } = string.Empty;

    /// <summary>Why Up is off, the footer's line at Backspace; null while it is on.</summary>
    public string? UpOff { get; private init; }

    /// <summary>The toolbar's six buttons, in their order.</summary>
    public IReadOnlyList<FileCommandState> Buttons { get; private init; } = [];

    /// <summary>The menu of the Add button.</summary>
    public IReadOnlyList<FileCommandState> AddMenu { get; private init; } = [];

    /// <summary>The menu of the rows selected; empty with none selected.</summary>
    public IReadOnlyList<FileCommandState> RowMenu { get; private init; } = [];

    /// <summary>
    /// The menu of the list's empty area, also of an empty folder and at Shift+F10 with nothing selected; empty where no folder is shown.
    /// </summary>
    public IReadOnlyList<FileCommandState> AreaMenu { get; private init; } = [];

    /// <summary>
    /// The file whose earlier versions Restore… waits for (<see cref="KnownVersions.Read"/>); null where it waits for none: they are
    /// known, it isn't one file, or nothing restores it here anyway.
    /// </summary>
    public string? LooksFor { get; private init; }

    /// <summary>
    /// For a folder with <paramref name="chosen"/> of its <paramref name="items"/> rows selected; <paramref name="add"/> is why no files and no folders are added there, and
    /// <paramref name="newFolder"/> why none is made.
    /// </summary>
    internal static FolderActions Of(
        FolderRead folder, FilesContext context, FolderKnown known, List<BayBrowseEntry> chosen, (string? Files, string? Folders) add, string? newFolder, bool busy,
        KnownVersions? versions, int items)
    {
        var restore = RestoreOff(folder, context, chosen, known, versions);
        var made = Made(
            busy, CopyOff(chosen), add, newFolder, RenameOff(folder, context, chosen, known), restore, DeleteOff(folder, context, chosen, known));
        return made with
        {
            Footer = folder.Browse.Entries.Count == 0 ? string.Empty
                : known.Administrator && items > 0 && chosen.Count == 0 && (add.Files is null || add.Folders is null)
                    ? FilesTexts.Footer(items, 0, null) + ". " + FilesTexts.DropsNeedNoAdministrator
                : FilesTexts.Footer(items, chosen.Count, chosen.Exists(entry => entry.IsFolder || FolderPane.IsBig(entry)) ? null : chosen.Sum(entry => (long)entry.Size)),
            UpOff = busy ? CardTexts.WaitForPage : folder.Inner.Length == 0 ? FilesTexts.AtTheTop(folder.Place) : null,
            RowMenu = [.. MenuOf(folder, chosen, made.Buttons, versions), .. OfOne(folder, context, known, chosen, busy)],
            AreaMenu =
            [
                made.AddMenu[0] with { Label = "Add _files from this PC…" }, made.AddMenu[1] with { Label = "Add a f_older from this PC…" }, made.Buttons[2],
                .. known.Sort.Menu(folder.Place),
            ],
            LooksFor = restore == FilesTexts.LooksForVersions ? chosen[0].Name : null,
        };
    }

    /// <summary>Where no folder is shown: all six buttons off, each saying why, and no menu but the Add button's.</summary>
    internal static FolderActions Of(NoFolder none, bool busy)
    {
        var off = none.Reason;
        return Made(busy, off, (off, off), off, off, off, off) with
        {
            // A folder that is still read, or couldn't be, has one above it all the same.
            UpOff = busy ? CardTexts.WaitForPage : none.Place is not { } place ? off : none.Inner.Length == 0 ? FilesTexts.AtTheTop(place) : null,
        };
    }

    private static FolderActions Made(bool busy, string? copy, (string? Files, string? Folders) add, string? newFolder, string? rename, string? restore, string? delete)
    {
        return new FolderActions
        {
            Buttons =
            [
                State(FileCommand.CopyToPc, "Cop_y to this PC…", FilesTexts.CopyTip, copy),
                State(FileCommand.Add, "_Add from this PC", FilesTexts.AddTip, add.Files is null || add.Folders is null ? null : add.Files),
                State(FileCommand.NewFolder, "Ne_w folder…", FilesTexts.NewFolderTip, newFolder),
                State(FileCommand.Rename, "Re_name…", FilesTexts.RenameTip, rename),
                State(FileCommand.Restore, "Re_store…", FilesTexts.RestoreTip, restore),
                State(FileCommand.Delete, "_Delete…", FilesTexts.DeleteTip, delete),
            ],
            AddMenu = [State(FileCommand.AddFiles, "_Files…", null, add.Files), State(FileCommand.AddFolder, "A f_older…", null, add.Folders)],
        };

        FileCommandState State(FileCommand command, string label, string? tip, string? off) =>
            (busy ? CardTexts.WaitForPage : off) is { } why ? new(command, label, tip, false, why) : new(command, label, tip, true, null);
    }

    // ---- Why a button is off ----

    private static string? CopyOff(List<BayBrowseEntry> chosen) =>
        chosen.Count == 0 ? FilesTexts.SelectToCopy : chosen.TrueForAll(FolderPane.IsBig) ? FilesTexts.OnlySmaller : null;

    private static string? RenameOff(FolderRead folder, FilesContext context, List<BayBrowseEntry> chosen, FolderKnown known)
    {
        if (chosen is not [var one])
        {
            return FilesTexts.SelectToRename;
        }

        var plan = RenameFiles.Ask(folder, one.Name, context, known.Time);
        return known.NoWrites ?? plan.Off ?? RenameFiles.Owned(folder, context, known.Top) ?? known.Held.GetValueOrDefault(one.Name) ?? plan.Refusal?.News.Detail;
    }

    private static string? RestoreOff(FolderRead folder, FilesContext context, List<BayBrowseEntry> chosen, FolderKnown known, KnownVersions? versions) =>
        chosen is not [{ IsFolder: false } one] ? FilesTexts.SelectToRestore
        : known.NoWrites is { } waits ? waits
        : RenameFiles.Owned(folder, context, known.Top) is { } owned ? owned
        : known.Held.GetValueOrDefault(one.Name) is { } held ? held
        : versions?.AreOf(folder, one.Name) != true ? FilesTexts.LooksForVersions
        : versions.Error is { } error ? error
        : versions.Plan is null ? FilesTexts.NoEarlierVersion
        : versions.Plan.Off;

    // What is known without a count of the folders selected, by DeleteFiles' own rules; the rest its plan says.
    private static string? DeleteOff(FolderRead folder, FilesContext context, List<BayBrowseEntry> chosen, FolderKnown known)
    {
        if (chosen.Count == 0)
        {
            return FilesTexts.SelectToDelete;
        }

        if (known.NoWrites is { } waits)
        {
            return waits;
        }

        if (chosen.Find(entry => known.Held.ContainsKey(entry.Name)) is { } held)
        {
            return known.Held[held.Name];
        }

        if (RenameFiles.Owned(folder, context, known.Top) is { } owned)
        {
            return owned;
        }

        var card = folder.Place.Slot is not null && folder.Inner.Length == 0 ? RenameFiles.Facts(folder.Place, context) : null;
        foreach (var entry in chosen)
        {
            var never = entry.Verdict.Class == BayPathClass.Never ? entry.Verdict.Reason
                : card is not null && entry.IsFolder ? CardRules.NotDeleted(card, entry.Name)
                : null;
            if (never is not null)
            {
                return FilesTexts.NeverDeleted(BayWire.NameText(entry.Name), never, chosen.Count == 1);
            }
        }

        return OplLost.Off(folder.Place, folder.Inner, chosen, context.Setup) ?? DeleteFiles.WhyLastWay(context.Setup, [.. chosen.Select(entry => RenameFiles.PathOf(folder, entry.Wire))]);
    }

    // ---- The rows' menu ----

    // For whoever edits a launcher's settings by hand: where the one selected is, as those write it; and a program straight into the menu.
    private static IEnumerable<FileCommandState> OfOne(FolderRead folder, FilesContext context, FolderKnown known, List<BayBrowseEntry> chosen, bool busy)
    {
        if (chosen is not [var one])
        {
            yield break;
        }

        var path = RenameFiles.PathOf(folder, one.Wire);
        var noPath = Ps2PathText.Of(path) is null ? FilesTexts.NoLauncherPath : null;
        yield return State(FileCommand.CopyPath, "Copy PS2 _path", FilesTexts.CopyPathTip, noPath) with { StartsGroup = true };
        if (!one.IsFolder && one.Name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase))
        {
            var inSave = RenameFiles.TopFolder(folder, context, known.Top) is { } top && CardRules.OwnerOf(top.Facts, top.Name) == CardFolderOwner.Save;
            yield return State(
                FileCommand.AddToMenu, "Add to the start-_up menu…", FilesTexts.AddToMenuTip, inSave ? FilesTexts.PartOfASave : noPath ?? known.MenuOff(path));
        }

        FileCommandState State(FileCommand command, string label, string tip, string? off) =>
            (busy ? CardTexts.WaitForPage : off) is { } why ? new(command, label, tip, false, why) : new(command, label, tip, true, null);
    }

    private static List<FileCommandState> MenuOf(FolderRead folder, List<BayBrowseEntry> chosen, IReadOnlyList<FileCommandState> buttons, KnownVersions? versions)
    {
        if (chosen.Count == 0)
        {
            return [];
        }

        var one = chosen.Count == 1 ? chosen[0] : null;
        var menu = new List<FileCommandState> { Button(FileCommand.CopyToPc), Button(FileCommand.Rename), Button(FileCommand.Delete) };
        if (one is { IsFolder: true })
        {
            menu.Insert(0, Button(FileCommand.CopyToPc) with { Command = FileCommand.Open, Label = "_Open", Tip = null });
        }
        else if (one is not null && versions is { Plan: not null } && versions.AreOf(folder, one.Name))
        {
            menu.Insert(2, Button(FileCommand.Restore) with { Label = "Restore earlier _version…" });
        }

        return menu;

        FileCommandState Button(FileCommand command) => buttons.First(button => button.Command == command);
    }
}
