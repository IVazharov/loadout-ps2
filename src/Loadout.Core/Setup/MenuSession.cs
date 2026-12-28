using System.Globalization;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>
/// A row of the Start-up menu tab's list, as a <see cref="MenuSession"/> has it: its name (for PS2BBL the button's, "No
/// button", "L2"; for an OSDMenu separator its name without <c>$!</c>), what it starts in plain words (STARTS; PS2BBL
/// Extended's name for its button; empty for a separator), its tooltip (its paths as written, one a line, after "Starts by
/// itself when you hold no button." for No button and the program in words where Extended's name shows as STARTS), whether
/// it is changed or new (the amber bar), whether it is an OSDMenu separator, and whether Remove can take it out, with the
/// refusal line for its tooltip and beside the toolbar when it can't. <see cref="Missing"/> is true when Loadout can
/// tell that none of its paths is there (STARTS's " · missing"): the row is in AppWarn, and its tooltip says first what
/// to do (<see cref="MenuTargets.MissingAdvice"/>).
/// </summary>
public sealed record MenuRow(string Name, string Starts, string ToolTip, bool Changed, bool IsSeparator, bool RemoveEnabled, string RemoveWhy)
{
    public bool Missing { get; init; }

    /// <summary>True for an item that came with the launcher (<see cref="MenuTargets.IsLaunchersOwn"/>) and whose program isn't there: muted, not <see cref="Missing"/>.</summary>
    public bool OwnNotThere { get; init; }
}

/// <summary>
/// A choice of Add item… and of PS2BBL's Add…: <see cref="Text"/> as the picker shows it ("wLaunchELF", "Loadout Bay",
/// "NHDDL (already in the menu)", "The PS2's own menu", "The disc in the drive", "Browser · in the menu until 26 Nov 2026",
/// "Another program on the PS2…"), <see cref="Name"/> the name box's start, and the paths and arguments the new item
/// starts, in the launcher's own form.
/// </summary>
public sealed record AddChoice(string Text, string Name, IReadOnlyList<string> Paths, IReadOnlyList<string> Args)
{
    /// <summary>
    /// True for "Another program on the PS2…": the last choice, with no path, which opens the paths dialog, and the choice
    /// <see cref="MenuSession.AnotherProgram"/> makes of the paths typed there, which Save's question names with them.
    /// </summary>
    public bool IsAnotherProgram { get; init; }

    /// <summary>True for an older item from a copy that can't be told to be of this PS2, where Loadout knows more than one: its text says so, and Add never opens on it.</summary>
    public bool InDoubt { get; init; }
}

/// <summary>
/// One start-up menu as the Start-up menu tab edits it (<see cref="StartupMenu"/>, a launcher's menu or PS2BBL's buttons):
/// its rows as edited, what can be done to each, what Add item… offers (<see cref="Choices"/>), the save bar's line, the
/// changes Save's question names (<see cref="ChangeItems"/>) and the files a save writes (<see cref="Files"/>). The edits
/// stay here, on the PC, until Save. It is immutable: each edit gives a new one, <see cref="Undo"/> the menu as read.
/// </summary>
/// <remarks>
/// <para>
/// The rules are the design's "Editing", "PS2BBL's buttons", "Loadout Bay's own item", "What a save writes" and "Save". A
/// session holds its rows, each the item or button it was read as, or a new one; the files a save writes are made from
/// the files as read by the fewest changes that give those rows, the same whatever order the edits came in: the items
/// taken out go (every line of each), the renamed get their name line anew, the new go where the file puts them, above
/// the items numbered 98 to 100 at the bottom or at the end, with the number <see cref="MenuFile.Add"/> gives (as the
/// Apps page's "add Loadout Bay to the menu" does), and only when the order then differs from the rows' are the items
/// numbered again (<see cref="MenuFile.Move"/>). So a move and a move back write nothing, and with two files ("Save writes
/// both") each gets the same edits in its own text, numbers and line endings. PS2BBL's removed entries go, the moved take
/// their new button in their place (by way of a free button when two swap), the new go to the end
/// (<see cref="Ps2bblFile.Add"/>).
/// </para>
/// <para>
/// Every edit it allows keeps the files strict, so their ToBytes never throws: a name is as <see cref="MenuNames.Fit"/>
/// leaves it (printable ASCII, 79 characters at most; callers fit what is typed) and never starts with <c>$</c>
/// (<see cref="MenuNames.Refusal"/>), a path or argument is checked as a launcher's line takes it (one line, Latin-1, no
/// control byte but BEL) and one Loadout Bay's guard reads (<see cref="LauncherValue.Unparses"/>: one it couldn't read
/// would leave the PS2's whole start-up unread to it), an item has one to three paths in FreeMcBoot's family, nothing is added to a full
/// menu, a button is taken only while it is free, and MenuFile's and Ps2bblFile's changes of a strict file keep it
/// strict. The files are read back strictly all the same, and one that weren't would throw rather than be written.
/// </para>
/// <para>
/// Remove is refused on a row the PS2 needs to start Loadout Bay: <see cref="BayWays.Refuses"/> of the PS2 as read and its
/// files with the session's edits and that removal, judged once per session and row; renaming or moving it never is. A
/// change counts once: a rename, a move (the rows out of the longest run kept in their order, of runs as long the one with
/// the fewest the user moved), a removal, a new item; for PS2BBL a new entry, a moved one, a removed one, or a button
/// given another app.
/// </para>
/// </remarks>
public sealed class MenuSession
{
    private const string Refusal = "Loadout Bay could no longer be started. Keep ";

    private const string InTheMenu = " (already in the menu)";

    private const string Dot = " · ";

    private const string Arrow = " → ";

    private const string AutoKey = "AUTO";

    private const string SeparatorMark = "$!";

    private const string Ps2bbl = "PS2BBL";

    private const string OwnMenu = "The PS2's own menu";

    private const string AnotherText = "Another program on the PS2…";

    private const string Disc = "The disc in the drive";

    private const string BayName = "Loadout Bay";

    private const string NoButtonLine = "Something must start when no button is held: give No button another app first.";

    private const string NoWayLine = "Loadout Bay isn't in a start-up menu: Add item… can put it there.";

    // The save bar's line when the changes as a whole would leave no way to start Loadout Bay, as after a read that took
    // away the way they leaned on.
    private const string RefusedLine = "Loadout Bay could no longer be started after these changes: Undo changes puts its way back.";

    private const string AutoTip = "Starts by itself when you hold no button.";

    private const string Unsafe = "Loadout couldn't make this change so that the launcher reads every line of the file.";

    // FreeMcBoot's family's path1_ to path3_; PS2BBL's E1 to E3, PS2BBL Extended's E1 to E10.
    private const int FreeMcBootPaths = 3;

    private const int Ps2bblPaths = 3;

    private const int ExtendedPaths = 10;

    /// <summary>The most files Loadout Bay's guard keeps track of as ones a launcher starts (guard.h's GUARD_LIST_MAX).</summary>
    public const int GuardListMax = 512;

    private readonly Context _context;

    // The rows in the tab's order: the menu's, or PS2BBL's by its buttons.
    private readonly IReadOnlyList<Slot> _slots;

    // The rows the user moved, by id, which count as moved before the others.
    private readonly IReadOnlySet<int> _moved;

    // The id the next new row takes; a row read has its index as read.
    private readonly int _nextId;

    private readonly Lazy<IReadOnlyList<EditedFile>> _edited;

    private readonly Lazy<ChangeSet> _changes;

    private readonly Lazy<bool>[] _refusals;

    private readonly Lazy<IReadOnlyList<MenuRow>> _rows;

    private readonly Lazy<bool> _refused;

    private readonly Lazy<bool> _guardOver;

    private readonly Lazy<bool> _tooLong;

    private readonly Lazy<bool> _emptyFile;

    private readonly Lazy<bool> _noWayAfter;

    private MenuSession(Context context, IReadOnlyList<Slot> slots, IReadOnlySet<int> moved, int nextId)
    {
        _context = context;
        _slots = slots;
        _moved = moved;
        _nextId = nextId;
        _edited = new Lazy<IReadOnlyList<EditedFile>>(() => Apply(_slots, ordered: true));
        _changes = new Lazy<ChangeSet>(ChangesNow);
        _refusals = [.. Enumerable.Range(0, slots.Count).Select(index => new Lazy<bool>(() => RefusesWithout(index)))];
        _rows = new Lazy<IReadOnlyList<MenuRow>>(RowsNow);
        _refused = new Lazy<bool>(() => Changes > 0 && BayWays.Refuses(_context.Snapshot, Files()));
        _guardOver = new Lazy<bool>(() => GuardOver(null));
        _tooLong = new Lazy<bool>(() => Files().Values.Any(bytes => bytes is { Length: > SetupSaver.MaxMenuBytes }));
        _emptyFile = new Lazy<bool>(() => Files().Values.Any(bytes => bytes is { Length: 0 }));
        _noWayAfter = new Lazy<bool>(() => !BayWays.Any(Changes > 0 ? _context.Snapshot.With(Files()) : _context.Snapshot));
    }

    /// <summary>The menu as read.</summary>
    public StartupMenu Menu => _context.Menu;

    /// <summary>
    /// The menu with this session's edits, its first file's items or buttons as a save would write them, which Add item…'s
    /// choices are judged by (<see cref="Choices"/>, <see cref="ChoicesNote"/>); the menu as read when it can't be edited.
    /// </summary>
    public StartupMenu Edited => CanEdit ? _context.Menu with { Menu = _edited.Value[0].Menu, Buttons = _edited.Value[0].Buttons } : _context.Menu;

    /// <summary>The rows as edited, in the tab's order: the launcher's, or PS2BBL's buttons' (No button, Select, Start, L1 and on).</summary>
    public IReadOnlyList<MenuRow> Rows => _rows.Value;

    /// <summary>
    /// True when the menu can be changed: none of the reasons <see cref="StartupMenu.ReadOnly"/> gives, and every file read
    /// whole, strictly, with the same items. Else the rows show what Loadout could read and every edit throws.
    /// </summary>
    public bool CanEdit => _context.CanEdit;

    /// <summary>The changes a save makes, as <see cref="ChangeItems"/> counts them: the save bar's "3 changes", the tab's dot.</summary>
    public int Changes => _changes.Value.Items.Count;

    /// <summary>
    /// One line per change, for Save's question: "Renamed: wLaunchELF → wLE 2026", "Moved: Loadout Bay, now 1st", "Removed:
    /// Browser", "Added: NHDDL", a removal that leaves no item starting OPL with " · no menu item starts OPL after this";
    /// PS2BBL's "Added: wLaunchELF on R1", "Moved: wLaunchELF from R1 to L1", "Removed: wLaunchELF on R1", "No button: Open
    /// PS2 Loader → NHDDL" (a button whose entry went given another app).
    /// </summary>
    public IReadOnlyList<string> ChangeItems => _changes.Value.Items;

    /// <summary>True when Add item… (PS2BBL's Add…) can add: a menu with room, or a free button.</summary>
    public bool CanAdd => CanEdit && (IsButtons ? FreeButtons.Count > 0 : _slots.Count < _context.Capacity);

    /// <summary>
    /// Why Add stays off, for its tooltip (L9): "Free HDBoot's menu holds 100 items at most." (OSDMenu's 200), "Every button
    /// starts something already."; empty while it can add, and for a menu that can't be edited.
    /// </summary>
    public string AddWhy => !CanEdit || CanAdd ? string.Empty
        : IsButtons ? "Every button starts something already."
        : _context.Menu.Title + " holds " + _context.Capacity.ToString(CultureInfo.InvariantCulture) + " items at most.";

    /// <summary>
    /// PS2BBL's buttons that start nothing, in the order a new entry takes them: No button first when it is free, then
    /// Loadout Bay's buttons (L2, R2, L1, L3, R3), then the rest in the tab's order (<see cref="Ps2bblFile.FreeKeys"/>).
    /// None for a menu.
    /// </summary>
    public IReadOnlyList<string> FreeButtons => IsButtons && CanEdit ? _edited.Value[0].Buttons!.FreeKeys : [];

    /// <summary>
    /// True when Save may save: a change, no No button left empty that had an entry, no change that would leave Loadout
    /// Bay no way to start (<see cref="BayWays.Refuses"/>), and no items added that would pass the files Loadout Bay's
    /// guard keeps track of on the PS2 as read now (PA7, judged again at each read, as another menu's save or the Apps
    /// page may have added files since an item was added here; an item that was in the menu stays counted until the read
    /// after a save, so removing one doesn't turn Save on), no file longer than Loadout Bay reads
    /// (<see cref="SetupSaver.MaxMenuBytes"/>), and none left with nothing in it, which Loadout Bay doesn't write. Save
    /// itself counts again on the PS2 as it is then (<see cref="SetupSaver.SaveAsync"/>), which a read that failed after a
    /// save, or a launcher's file written from another page, may have left the page not knowing.
    /// </summary>
    public bool CanSave => CanEdit && Changes > 0 && !NoButtonLeftEmpty && !_refused.Value && !_guardOver.Value && !_tooLong.Value && !_emptyFile.Value;

    /// <summary>
    /// The save bar's line: "Free HDBoot shows the menu the next time the PS2 starts." (PS2BBL: "PS2BBL uses them the next
    /// time the PS2 starts."), after "2 changes · " with changes; in its place, after the count, "After this, no menu item
    /// starts OPL." when the changes leave none (PS2BBL: "…no button…"), or "Loadout Bay isn't in a start-up menu: Add
    /// item… can put it there." while the PS2 has no way to start Loadout Bay, which is on the hard disk and could go in this
    /// menu; and alone, as a warning, the refusals no single control shows: PS2BBL's No button left empty (L16), a change
    /// that would leave Loadout Bay no way to start, or items added that would pass the files Loadout Bay's guard keeps
    /// track of (<see cref="MenuTexts.GuardFullAtSave"/>), or a file longer than it reads
    /// (<see cref="MenuTexts.TooLongAtSave"/>), or one left with nothing in it ("Loadout can't save a menu file with nothing
    /// in it: keep at least one item."). Empty for a menu that can't be edited, where no change of Loadout's comes at the next
    /// start and the line under the heading says why.
    /// </summary>
    public string BarLine
    {
        get
        {
            if (!CanEdit)
            {
                return string.Empty;
            }

            var usual = IsButtons ? "PS2BBL uses them the next time the PS2 starts." : _context.Menu.Launcher + " shows the menu the next time the PS2 starts.";

            if (NoButtonLeftEmpty)
            {
                return NoButtonLine;
            }

            if (_refused.Value)
            {
                return RefusedLine;
            }

            if (_guardOver.Value)
            {
                return MenuTexts.GuardFullAtSave;
            }

            if (_tooLong.Value)
            {
                return MenuTexts.TooLongAtSave(IsButtons);
            }

            if (_emptyFile.Value)
            {
                return IsButtons ? "Loadout can't save PS2BBL's file with nothing in it: keep at least one button's program."
                    : "Loadout can't save a menu file with nothing in it: keep at least one item.";
            }

            var count = Changes > 0 ? Count(Changes) + Dot : string.Empty;
            return count + (_changes.Value.OplGone ? (IsButtons ? "After this, no button starts OPL." : "After this, no menu item starts OPL.")
                : NoWayYet ? NoWayLine
                : usual);
        }
    }

    /// <summary>True when <see cref="BarLine"/> is a refusal, shown in AppWarn.</summary>
    public bool BarLineIsWarning => CanEdit && (NoButtonLeftEmpty || _refused.Value || _guardOver.Value || _tooLong.Value || _emptyFile.Value);

    /// <summary>The list's empty text (L8): "Free HDBoot's menu has no items. Add one."; "PS2BBL's buttons start nothing. Add one."</summary>
    public string EmptyText => IsButtons ? "PS2BBL's buttons start nothing. Add one." : _context.Menu.Title + " has no items. Add one.";

    private bool IsButtons => _context.Menu.IsButtons;

    private bool IsOsdMenu => _context.Menu.Family == MenuFamily.OsdMenu;

    // PS2BBL's No button had an entry and has none now.
    private bool NoButtonLeftEmpty => IsButtons && _context.Entries.Any(entry => entry.Key == AutoKey) && !_slots.Any(slot => slot.Key == AutoKey);

    // No way yet to start Loadout Bay, before and after the changes, while it is on the hard disk and could go in this menu.
    private bool NoWayYet =>
        _context.BayOnHardDisk && _context.NoWayNow && StartupMenus.CanTakeBay(Edited, _context.Snapshot) && _noWayAfter.Value;

    /// <summary>The session for <paramref name="menu"/> of the PS2 <paramref name="snapshot"/> holds, with nothing changed.</summary>
    public static MenuSession From(StartupMenu menu, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(snapshot);
        var context = new Context(menu, snapshot);
        return new MenuSession(context, context.Read, new HashSet<int>(), context.Read.Count);
    }

    /// <summary>
    /// What Add item… and PS2BBL's Add… offer, for <paramref name="menu"/> as the tab has it (<see cref="Edited"/>): Loadout
    /// Bay first when the menu doesn't start it, while it is on the hard disk and its item can go in this menu
    /// (<see cref="StartupMenus.CanTakeBay"/>); the other apps on the hard disk, by title, when its launcher may start an app
    /// there (Free HDBoot and HOSDMenu wherever their file is, else a file on the hard disk or one that names a path there;
    /// never FunTuna), each " · in the menu" when it is there already (Loadout Bay too, then in its place); each path the
    /// launcher's form of the app's file, as <see cref="LauncherConfigs.BayEntryPath"/> writes Loadout Bay's; "The PS2's own
    /// menu" and "The disc in the drive" with the values the launcher's own default file uses; then each item an older
    /// version of this menu had and it doesn't (by its paths), and that doesn't start first an app listed above (one
    /// entry per target: the app's stays), newest first, from the copies on this PC of the same
    /// launcher's file (<paramref name="olderVersions"/>, <see cref="OlderVersions"/>; the copy's file name decides, so Free
    /// HDBoot's and FreeMcBoot's never mix), as "Browser · in the menu until 26 Nov 2026" with the date of the newest copy
    /// that had it, with its name (fitted, as every <see cref="AddChoice.Name"/> is, for the name box) and all its paths, and
    /// its arguments only for OSDMenu; PS2BBL's as "ESR.ELF on memory card 1 · on R2 until 26 Nov 2026", with no more paths
    /// than every one of the menu's files takes. With <paramref name="several"/>, the PS2s Loadout knows where they are more than one, those of a copy that can't be
    /// told to be of this PS2 come after its own, and say so (<see cref="SeveralPs2s.Doubt"/>). A choice whose paths a launcher's line couldn't hold, or Loadout Bay's guard
    /// couldn't read, isn't offered, so every choice offered can be added. Last, "Another program on the PS2…"
    /// (<see cref="AddChoice.IsAnotherProgram"/>, no path), whose paths its dialog gives (<see cref="AnotherProgram"/>).
    /// </summary>
    public static IReadOnlyList<AddChoice> Choices(StartupMenu menu, SetupSnapshot snapshot, IReadOnlyList<(SetupCopy Copy, byte[] Content)> olderVersions, SeveralPs2s? several = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(olderVersions);
        var started = Started(menu);
        bool InMenu(string elfPath) => started.Any(paths => paths.Any(path => MenuTargets.HardDiskPath(path) is { } onDisk && Same(onDisk, elfPath)));

        var bay = BayWays.BayIsInOplsApps(snapshot) && StartupMenus.CanTakeBay(menu, snapshot) ? LauncherConfigs.BayEntryPath(snapshot.Info) : null;
        var bayThere = bay is not null && InMenu(MenuTargets.HardDiskPath(bay)!);
        var choices = new List<AddChoice>();
        if (bay is not null && !bayThere)
        {
            choices.Add(new AddChoice(BayName, BayName, [bay], []));
        }

        var hardDisk = StartupMenus.StartsFromHardDisk(menu);
        foreach (var app in snapshot.Apps)
        {
            if (app.IsLoadoutBay)
            {
                if (bayThere)
                {
                    choices.Add(new AddChoice(BayName + InTheMenu, BayName, [bay!], []));
                }
            }
            else if (hardDisk && OnHardDisk(app) && LauncherPath(app.ElfPath) is var path && Writable([path], fits: true))
            {
                choices.Add(new AddChoice(app.Title + (InMenu(app.ElfPath) ? InTheMenu : string.Empty), MenuNames.Fit(app.Title).Name, [path], []));
            }
        }

        // The apps' paths, Loadout Bay's too: an older item that starts one of them first isn't offered again.
        List<string> apps = [.. choices.Select(choice => choice.Paths[0])];
        string Marked(string text, string value) =>
            started.Any(paths => paths.Count > 0 && string.Equals(paths[0], value, StringComparison.OrdinalIgnoreCase)) ? text + InTheMenu : text;
        choices.Add(new AddChoice(Marked(OwnMenu, MenuTargets.OwnMenuValue(menu.Family)), OwnMenu, [MenuTargets.OwnMenuValue(menu.Family)], []));
        choices.Add(new AddChoice(Marked(Disc, MenuTargets.DiscValue(menu.Family)), Disc, [MenuTargets.DiscValue(menu.Family)], []));
        choices.AddRange(Older(menu, snapshot, olderVersions, started, apps, several));
        choices.Add(new AddChoice(AnotherText, string.Empty, [], []) { IsAnotherProgram = true });
        return choices;
    }

    /// <summary>
    /// The choice of "Another program on the PS2…" for the paths its dialog gives (<see cref="MenuPaths"/>), one to three
    /// values of the forms <see cref="LauncherValue.Make"/> writes, named for PS2BBL's change line by its first path in
    /// words ("MYAPP.ELF on memory card 1"); a menu's item takes the name typed in Add item…'s box.
    /// </summary>
    /// <exception cref="ArgumentException">No path, more than three, or one of another form.</exception>
    public static AddChoice AnotherProgram(IReadOnlyList<string> paths, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (paths.Count is 0 or > MenuPaths.RowCount || paths.Any(path => LauncherValue.Split(path) is null))
        {
            throw new ArgumentException("Another program's paths are the paths dialog's, one to three.", nameof(paths));
        }

        return new AddChoice(AnotherText, MenuTargets.Words(paths[0], [], snapshot), [.. paths], []) { IsAnotherProgram = true };
    }

    /// <summary>
    /// The choice Add item… and Add… open on: the first of <paramref name="choices"/> (<see cref="Choices"/>) not already
    /// in the menu, so it doesn't offer a copy of an item there, never "Another program on the PS2…" nor an item that may be of
    /// another PS2's menu; the first when every one is.
    /// </summary>
    public static int FirstChoice(IReadOnlyList<AddChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var first = choices.ToList().FindIndex(choice =>
            choice is { IsAnotherProgram: false, InDoubt: false } && !choice.Text.EndsWith(InTheMenu, StringComparison.Ordinal) && !choice.Text.Contains(" · in the menu until ", StringComparison.Ordinal));
        return Math.Max(0, first);
    }

    /// <summary>
    /// The note under Add item…'s picker when it leaves the hard disk's apps out (<see cref="Choices"/>): "FreeMcBoot on
    /// memory card 1 starts nothing from the hard disk, so Loadout can't be sure it could start these apps.", or for
    /// FunTuna "FunTuna has no hard disk support, so it can't start these apps."; empty when it offers them, or there is
    /// none to leave out.
    /// </summary>
    public static string ChoicesNote(StartupMenu menu, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (StartupMenus.StartsFromHardDisk(menu) || !snapshot.Apps.Any(OnHardDisk))
        {
            return string.Empty;
        }

        return menu.Launcher == StartupMenus.FunTuna
            ? "FunTuna has no hard disk support, so it can't start these apps."
            : menu.Launcher + " " + MenuTexts.Places(menu.Paths, "or") + " starts nothing from the hard disk, so Loadout can't be sure it could start these apps.";
    }

    /// <summary>
    /// The older versions of <paramref name="menu"/>'s files for Add item… (<see cref="Choices"/>): each copy on this PC of
    /// one of its files that can be restored on the PS2 with <paramref name="consoleKey"/> (<see cref="SetupCopies.Restorable"/>), with the bytes
    /// read from it, newest first; a copy that can't be read now, or no longer holds the bytes recorded, is left out.
    /// </summary>
    public static IReadOnlyList<(SetupCopy Copy, byte[] Content)> OlderVersions(SetupCopyStore store, StartupMenu menu, string? consoleKey)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(menu);
        var versions = new List<(SetupCopy Copy, byte[] Content)>();
        foreach (var copy in menu.Paths.SelectMany(path => SetupCopies.Restorable(store, path, consoleKey)))
        {
            try
            {
                var content = File.ReadAllBytes(copy.File);
                if (content.LongLength == copy.Size)
                {
                    versions.Add((copy, content));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Changed or gone since it was checked: not offered.
            }
        }

        return [.. versions.OrderByDescending(version => version.Copy.Saved)];
    }

    /// <summary>The Menu row's entry for <paramref name="menu"/>: its <see cref="StartupMenu.ComboText"/>, with " · 1 change" or " · 2 changes" after it while it has changes.</summary>
    public static string ComboText(StartupMenu menu, int changes)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return changes > 0 ? menu.ComboText + Dot + Count(changes) : menu.ComboText;
    }

    /// <summary>True when Move up can move row <paramref name="index"/>: a menu that can be edited, not its first row; never PS2BBL's.</summary>
    public bool CanMoveUp(int index) => CanEdit && !IsButtons && index > 0 && index < _slots.Count;

    /// <summary>True when Move down can move row <paramref name="index"/>: a menu that can be edited, not its last row; never PS2BBL's.</summary>
    public bool CanMoveDown(int index) => CanEdit && !IsButtons && index >= 0 && index < _slots.Count - 1;

    /// <summary>
    /// The session with row <paramref name="index"/> renamed to <paramref name="name"/>, which the caller fits first
    /// (<c>MenuNames.Fit(typed).Name</c>, whose note Rename… shows under the box), without its spaces at the ends; an OSDMenu
    /// separator stays one. A name the launcher shows as the one read, which differs from it only by spaces at its end, is
    /// that name, so its line stays as it is. This one when the name is the same.
    /// </summary>
    /// <exception cref="InvalidOperationException">The menu can't be edited, or is PS2BBL's, which has no names.</exception>
    /// <exception cref="ArgumentException">
    /// A name <see cref="MenuNames.Fit"/> would change, one <see cref="MenuNames.Refusal"/> refuses (it starts with $), or an empty one.
    /// </exception>
    public MenuSession Rename(int index, string name)
    {
        var slot = Editable(index);
        if (IsButtons)
        {
            throw new InvalidOperationException("PS2BBL's buttons have no names.");
        }

        var value = Checked(name, nameof(name));
        if (IsSeparator(slot))
        {
            value = SeparatorMark + value;
        }

        if (slot.Origin >= 0 && value == Trimmed(_context.Items[slot.Origin].Name))
        {
            value = _context.Items[slot.Origin].Name;
        }

        return value == slot.Name ? this : With([.. _slots.Select((each, at) => at == index ? each with { Name = value } : each)]);
    }

    /// <summary>The session without row <paramref name="index"/>; Undo, or Cancel on Save's question, brings it back.</summary>
    /// <exception cref="InvalidOperationException">The menu can't be edited, or the row is the last way to start Loadout Bay (its <see cref="MenuRow.RemoveEnabled"/> is false).</exception>
    public MenuSession Remove(int index)
    {
        Editable(index);
        if (!RemoveAllowed(index))
        {
            throw new InvalidOperationException(RowRefusal(index));
        }

        return With([.. _slots.Where((_, at) => at != index)]);
    }

    /// <summary>The session with row <paramref name="index"/> moved to place <paramref name="to"/>; this one when <paramref name="to"/> is the row's place or past either end.</summary>
    /// <exception cref="InvalidOperationException">The menu can't be edited, or is PS2BBL's, whose buttons have no order.</exception>
    public MenuSession Move(int index, int to)
    {
        var slot = Editable(index);
        if (IsButtons)
        {
            throw new InvalidOperationException("PS2BBL's buttons have no order.");
        }

        if (to < 0 || to >= _slots.Count || to == index)
        {
            return this;
        }

        var slots = _slots.ToList();
        slots.RemoveAt(index);
        slots.Insert(to, slot);
        return new MenuSession(_context, slots, new HashSet<int>(_moved) { slot.Id }, _nextId);
    }

    /// <summary>
    /// Where <see cref="Add"/> puts a new row: above the rows of the items numbered 98 to 100 at the bottom of the menu as
    /// read (<see cref="MenuFile.AddsAt"/>), which Free HDBoot numbers so to keep them there, while they are still the last
    /// rows in their order; else at the end. PS2BBL's buttons have no order: their end.
    /// </summary>
    public int AddPlace
    {
        get
        {
            if (IsButtons || _context.MenuFiles.Count == 0)
            {
                return _slots.Count;
            }

            var bottom = _context.MenuFiles[0].AddsAt;
            var kept = _slots.Where(slot => slot.Origin >= bottom).Select(slot => slot.Origin).ToList();
            var last = _slots.Skip(_slots.Count - kept.Count).Select(slot => slot.Origin);
            return kept.Count > 0 && last.SequenceEqual(kept.Order()) ? _slots.Count - kept.Count : _slots.Count;
        }
    }

    /// <summary>
    /// The names of the rows a new row goes above (<see cref="AddPlace"/>), fitted as a note shows them: "Free HDBoot
    /// Configurator", "Restart System", "Shutdown System"; none when it goes at the end.
    /// </summary>
    public IReadOnlyList<string> StayLast => [.. _slots.Skip(AddPlace).Select(slot => Trimmed(MenuNames.Fit(Shown(slot.Name)).Name))];

    /// <summary>
    /// The session with a new row at <see cref="AddPlace"/>, starting <paramref name="choice"/>'s paths, named
    /// <paramref name="name"/>, which the caller fits first (<c>MenuNames.Fit(typed).Name</c>, as Add item…'s box shows it;
    /// a choice's <see cref="AddChoice.Name"/> is fitted already).
    /// </summary>
    /// <exception cref="InvalidOperationException">The menu can't be edited, is PS2BBL's (<see cref="AddButton"/>), or is full.</exception>
    /// <exception cref="ArgumentException">
    /// A name <see cref="MenuNames.Fit"/> would change, one <see cref="MenuNames.Refusal"/> refuses (it starts with $), or an
    /// empty one; a choice with no path, more than FreeMcBoot's family's three, or a path or argument a line can't hold or
    /// Loadout Bay's guard wouldn't read (<see cref="LauncherValue.Unparses"/>).
    /// </exception>
    public MenuSession Add(AddChoice choice, string name)
    {
        ArgumentNullException.ThrowIfNull(choice);
        Editable();
        if (IsButtons)
        {
            throw new InvalidOperationException("PS2BBL's buttons are added with a button.");
        }

        if (!CanAdd)
        {
            throw new InvalidOperationException(AddWhy);
        }

        var value = Checked(name, nameof(name));
        Check(choice, IsOsdMenu ? int.MaxValue : FreeMcBootPaths);
        if (GuardRefusal(choice) is { } full)
        {
            throw new InvalidOperationException(full);
        }

        var slots = _slots.ToList();
        slots.Insert(AddPlace, new Slot(_nextId, -1, value, string.Empty, choice));
        return new MenuSession(_context, slots, _moved, _nextId + 1);
    }

    /// <summary>
    /// PS2BBL: the session with <paramref name="key"/>, a free button, starting <paramref name="choice"/>'s paths. No name
    /// goes into the file (PS2BBL's entry is its <c>LK_</c> lines alone), so <see cref="AddChoice.Name"/> only names the
    /// change in Save's question.
    /// </summary>
    /// <exception cref="InvalidOperationException">The buttons can't be edited, it is a menu (<see cref="Add"/>), or the button starts something already.</exception>
    /// <exception cref="ArgumentException">
    /// A key that isn't a button's; a choice with no path, more paths than every one of the menu's files takes (PS2BBL's
    /// three, Extended's ten), or a path a line can't hold or Loadout Bay's guard wouldn't read.
    /// </exception>
    public MenuSession AddButton(string key, AddChoice choice)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(choice);
        Editable();
        if (!IsButtons)
        {
            throw new InvalidOperationException("A menu's items are added with a name.");
        }

        Free(key);
        Check(choice, _context.MostButtonPaths);
        if (GuardRefusal(choice) is { } full)
        {
            throw new InvalidOperationException(full);
        }

        return new MenuSession(_context, Sorted([.. _slots, new Slot(_nextId, -1, string.Empty, key, choice)]), _moved, _nextId + 1);
    }

    /// <summary>PS2BBL: the session with row <paramref name="index"/>'s entry, with all its lines, under <paramref name="key"/>, a free button.</summary>
    /// <exception cref="InvalidOperationException">The buttons can't be edited, it is a menu, or the button starts something already.</exception>
    /// <exception cref="ArgumentException">A key that isn't a button's.</exception>
    public MenuSession ChangeButton(int index, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Editable(index);
        if (!IsButtons)
        {
            throw new InvalidOperationException("A menu's items have no buttons.");
        }

        Free(key);
        return With(Sorted([.. _slots.Select((each, at) => at == index ? each with { Key = key } : each)]));
    }

    /// <summary>The menu as read, every edit dropped: Undo changes.</summary>
    public MenuSession Undo() => new(_context, _context.Read, new HashSet<int>(), _context.Read.Count);

    /// <summary>
    /// Why <paramref name="choice"/> can't be added (PA7): Loadout Bay's guard keeps track of at most
    /// <see cref="GuardListMax"/> files that the launchers' settings name (GUARD_LIST_MAX, launchers.c's add_value), and one
    /// more leaves the PS2's whole start-up unread to it (every menu Loadout leaves as it is, every ELF a question). The
    /// files it keeps are those CONSOLE_INFO lists (<see cref="Bay.BayConsoleInfo.LaunchPaths"/>), with this session's new
    /// items' and the choice's added, each once in any case; a value is counted as the guard reads it, or, where Loadout
    /// can't tell how it does, as one more file (a <c>mc?:</c> path as two), so the count is never short; a value in a
    /// place the guard never lets change (<see cref="LauncherValue.NeverPlace"/>) isn't counted, as add_value leaves it
    /// out (<see cref="MenuTargets.GuardOver"/>, the one count, which Save makes again on the PS2 as it is then). Null
    /// while it fits, and when Loadout Bay couldn't read the launchers' settings, which a new item doesn't change. Nor can a
    /// choice be added that would make a file of the menu longer than Loadout Bay reads (<see cref="SetupSaver.MaxMenuBytes"/>),
    /// under the choice's own name: a longer one typed is Save's to refuse (<see cref="CanSave"/>).
    /// </summary>
    public string? GuardRefusal(AddChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return GuardOver(choice) ? MenuTexts.GuardFull : TooLongWith(choice) ? MenuTexts.TooLongToAdd(IsButtons) : null;
    }

    // Whether a file of the menu would be too long with choice in it, on any free button for PS2BBL.
    private bool TooLongWith(AddChoice choice)
    {
        if (!CanAdd)
        {
            return false;
        }

        try
        {
            Check(choice, IsButtons ? _context.MostButtonPaths : IsOsdMenu ? int.MaxValue : FreeMcBootPaths);
            return new MenuSession(
                _context,
                IsButtons ? Sorted([.. _slots, new Slot(_nextId, -1, string.Empty, FreeButtons[0], choice)])
                    : [.. _slots, new Slot(_nextId, -1, choice.Name.Length > 0 ? choice.Name : "New", string.Empty, choice)],
                _moved,
                _nextId + 1)._tooLong.Value;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Not a choice that can be added yet, as while its paths are typed: that is said elsewhere.
            return false;
        }
    }

    // True when the files Loadout Bay's guard keeps track of, as read, with this session's new items' and choice's (when
    // given), would pass GuardListMax: MenuTargets.GuardOver, which SetupSaver counts again at Save.
    private bool GuardOver(AddChoice? choice)
    {
        var added = _slots.Where(slot => slot.Added is not null).Select(slot => slot.Added!);
        return MenuTargets.GuardOver(_context.Snapshot.Info, (choice is null ? added : added.Append(choice)).SelectMany(ValuesOf));

        IEnumerable<string> ValuesOf(AddChoice each) => [.. each.Paths, .. IsOsdMenu ? each.Args : []];
    }

    /// <summary>
    /// Row <paramref name="index"/>'s lines as a save writes them (the menu as read for one that can't be edited), each key
    /// whole with its value: a menu item's <c>name_</c>, <c>path…_</c> and <c>arg_</c> lines, a PS2BBL button's
    /// <c>LK_</c>, <c>NAME_</c> and <c>ARG_</c> lines, in the file's order; for the details panel, which only shows them.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> LinesAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _slots.Count);
        var slot = _slots[index];
        if (IsButtons)
        {
            return (CanEdit ? _edited.Value[0].Buttons : _context.Menu.Buttons)?.LinesOf(slot.Key) ?? [];
        }

        if (CanEdit)
        {
            return _edited.Value[0].Menu!.LinesOf(index);
        }

        return _context.Menu.Menu is { } read && slot.Origin >= 0 && slot.Origin < read.Items.Count ? read.LinesOf(slot.Origin) : [];
    }

    /// <summary>
    /// True when Remove or Change button… on row <paramref name="index"/> asks first (the design's "Stop PS2BBL starting
    /// FreeMcBoot by itself?", <see cref="MenuTexts.StopAuto"/> with <see cref="ChainedAt"/>): PS2BBL's No button entry as
    /// read, which starts a launcher that shows the menu seen at start-up.
    /// </summary>
    public bool AsksBeforeChanging(int index) =>
        IsButtons && index >= 0 && index < _slots.Count && _slots[index] is { Origin: >= 0, Key: AutoKey } slot
        && _context.Entries[slot.Origin].Key == AutoKey && ChainedAt(index) is not null;

    /// <summary>The launcher that PS2BBL's row <paramref name="index"/> starts and that shows its own menu ("FreeMcBoot", "OSDMenu"); null for any other row.</summary>
    public string? ChainedAt(int index) =>
        IsButtons && index >= 0 && index < _slots.Count
            ? PathsOf(_slots[index]).Select(MenuTargets.ChainedLauncher).FirstOrDefault(launcher => launcher is not null)
            : null;

    /// <summary>
    /// Row <paramref name="index"/>'s item as the dialogs name it: a menu item's name (a separator's without <c>$!</c>);
    /// for PS2BBL what its button starts in a word or two ("wLaunchELF", "BOOT.ELF", Extended's name), as in "Change the
    /// button for wLaunchELF" (<see cref="MenuTexts.ChangeButtonTitle"/>).
    /// </summary>
    public string ItemName(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _slots.Count);
        var slot = _slots[index];
        return IsButtons ? slot.Added?.Name ?? What(_context.Entries[slot.Origin]) : Shown(slot.Name);
    }

    /// <summary>
    /// The bytes of each of the menu's files a save writes, by path, in the order they are written (the dictionary's
    /// insertion order, the menu's <see cref="StartupMenu.Paths"/>), each file with the same edits in its own text (see the
    /// remarks); no value is ever null, as a save never deletes. Empty with no change or a menu that can't be edited.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]?> Files() => CanEdit && Changes > 0 ? FilesOf(_edited.Value) : new Dictionary<string, byte[]?>();

    /// <summary>
    /// The session for a new read of the PS2 (the read after either tab's save): this one's edits on top of
    /// <paramref name="menu"/> when it is the same menu and its files are byte for byte as this one read them, else a
    /// fresh one for what the PS2 has now.
    /// </summary>
    public MenuSession Rebase(StartupMenu menu, SetupSnapshot snapshot)
    {
        var fresh = From(menu, snapshot);
        var before = _context;
        var same = Changes > 0 && CanEdit && fresh.CanEdit
            && string.Equals(menu.Id, before.Menu.Id, StringComparison.OrdinalIgnoreCase)
            && menu.Paths.All(path => snapshot.File(path).Content is { } now && before.Snapshot.File(path).Content is { } was && now.AsSpan().SequenceEqual(was));
        return same ? new MenuSession(fresh._context, _slots, _moved, _nextId) : fresh;
    }

    // "1 change", "2 changes".
    internal static string Count(int changes) => changes == 1 ? "1 change" : changes.ToString(CultureInfo.InvariantCulture) + " changes";

    // What the menu's items or buttons start, each item's paths (no separator's).
    private static List<IReadOnlyList<string>> Started(StartupMenu menu) =>
        menu.Buttons is { } buttons ? [.. buttons.Entries.Select(entry => entry.Paths)]
        : [.. (menu.Menu?.Items ?? []).Where(item => !item.IsSeparator).Select(item => item.Paths)];

    // The items older versions of the menu had that it doesn't, newest first (see Choices), but one that starts first an
    // app's file (Loadout Bay's too) that the choices list: one entry per target, the app's staying.
    private static IEnumerable<AddChoice> Older(
        StartupMenu menu, SetupSnapshot snapshot, IReadOnlyList<(SetupCopy Copy, byte[] Content)> versions, List<IReadOnlyList<string>> started,
        IReadOnlyList<string> apps, SeveralPs2s? several)
    {
        var offered = new List<IReadOnlyList<string>>(started);
        bool New(IReadOnlyList<string> paths) =>
            paths.Count > 0 && !apps.Contains(paths[0], StringComparer.OrdinalIgnoreCase)
            && !offered.Exists(other => other.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase));
        string? Doubt(SetupCopy copy) => several?.Doubt(copy.ConsoleKey, snapshot.Info.ConsoleKey);
        foreach (var (copy, content) in versions.Where(version => version.Content is not null).OrderBy(version => Doubt(version.Copy) is not null).ThenByDescending(version => version.Copy.Saved))
        {
            var doubt = Doubt(copy);
            var until = " until " + copy.Saved.ToString("d MMM yyyy", CultureInfo.InvariantCulture) + doubt;
            if (menu.IsButtons)
            {
                if (!LauncherConfigs.FileName(copy.Ps2Path).EndsWith(".INI", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var most = MostButtonPaths(menu, snapshot);
                foreach (var entry in Ps2bblFile.Parse(content).Entries.Where(entry => New(entry.Paths) && Writable(entry.Paths, entry.Paths.Count <= most)))
                {
                    offered.Add(entry.Paths);
                    var name = entry.Name ?? Short(entry.Paths[0], entry.Args, snapshot);
                    var words = entry.Name ?? MenuTargets.Words(entry.Paths[0], entry.Args, snapshot);
                    yield return new AddChoice(words + " · on " + Ps2bblFile.ButtonName(entry.Key) + until, name, entry.Paths, []) { InDoubt = doubt is not null };
                }
            }
            else if (menu.Family is { } family && FamilyOf(copy.Ps2Path) == family)
            {
                var osd = family == MenuFamily.OsdMenu;
                foreach (var item in MenuFile.Parse(family, content).Items)
                {
                    // Its name as Add item…'s box takes it, fitted (its colour codes and accents as Fit leaves them).
                    var name = MenuNames.Fit(item.Name).Name;
                    IReadOnlyList<string> args = osd ? item.Args : [];
                    if (item.IsSeparator || !New(item.Paths) || Trimmed(name).Length == 0 || MenuNames.Refusal(name) is not null
                        || !Writable([.. item.Paths, .. args], item.Paths.Count > 0 && (osd || item.Paths.Count <= FreeMcBootPaths)))
                    {
                        continue;
                    }

                    offered.Add(item.Paths);
                    yield return new AddChoice(Trimmed(name) + " · in the menu" + until, name, item.Paths, args) { InDoubt = doubt is not null };
                }
            }
        }
    }

    // The launcher's family by its file's name, as the copy's file is named: Free HDBoot's and FreeMcBoot's never mix.
    private static MenuFamily? FamilyOf(string path) => LauncherConfigs.FileName(path).ToUpperInvariant() switch
    {
        "FREEHDB.CNF" => MenuFamily.FreeHdBoot,
        "FREEMCB.CNF" => MenuFamily.FreeMcBoot,
        "FUNTUNA.CNF" => MenuFamily.FunTuna,
        "OSDMENU.CNF" => MenuFamily.OsdMenu,
        _ => null,
    };

    // True when each value fits a launcher's line as Loadout writes one, Loadout Bay's guard reads it (an older item's
    // value it can't read would leave the whole start-up unread to it), and the rest holds.
    private static bool Writable(IEnumerable<string> values, bool fits)
    {
        try
        {
            foreach (var value in values)
            {
                LauncherLines.Checked(value, nameof(values));
                if (LauncherValue.Unparses(value))
                {
                    return false;
                }
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        return fits;
    }

    // An app with its file in OPL's APPS on the hard disk (Loadout Bay too).
    private static bool OnHardDisk(PsApp app) =>
        !app.IsRemoved && app.ElfPath.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase) && app.Files.Any(file => Same(file.Path, app.ElfPath));

    // An app's file on the hard disk in a launcher's form, as LauncherConfigs.BayEntryPath writes Loadout Bay's:
    // hdd0:+OPL/APPS/x/y.elf is hdd0:+OPL:pfs:/APPS/x/y.elf, hdd0:__common/OPL/APPS/… hdd0:__common:pfs:/OPL/APPS/….
    private static string LauncherPath(string elfPath)
    {
        var slash = elfPath.IndexOf('/', StringComparison.Ordinal);
        return elfPath[..slash] + ":pfs:" + elfPath[slash..];
    }

    // Paths in words, as STARTS says them without " · missing": "MYAPP.ELF on memory card 1, or MYAPP.ELF on the USB stick".
    private string Words(IReadOnlyList<string> paths) => MenuTargets.PathsInWords(paths, [], _context.Snapshot);

    // What a value starts, in a word or two, as the questions name a button's entry: an app by its title, a launcher that
    // shows its menu by its name, a file by its name, a command by its meaning (MenuTargets.Named, without the place).
    private static string Short(string value, IReadOnlyList<string> args, SetupSnapshot snapshot) => MenuTargets.Named(value, args, snapshot).Name;

    // A path that may start an OPL (BayWays' wider reading: an OPNPS2LD* name, an app known as OPL, or "OPL" in its name).
    private static bool StartsOpl(SetupSnapshot snapshot, string path) => !path.StartsWith('$') && BayWays.MaybeIsOpl(snapshot, path);

    // "1st", "2nd", "3rd", "4th", "11th", "21st".
    private static string Ordinal(int number)
    {
        var suffix = (number % 100) is 11 or 12 or 13 ? "th" : (number % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
        return number.ToString(CultureInfo.InvariantCulture) + suffix;
    }

    // A name as the caller fitted it (MenuNames.Fit: printable ASCII, 79 characters at most), not refused, without its
    // spaces at the ends.
    private static string Checked(string name, string parameter)
    {
        ArgumentNullException.ThrowIfNull(name, parameter);
        if (MenuNames.Fit(name).Name != name)
        {
            throw new ArgumentException("A name goes into the PS2's menu as MenuNames.Fit leaves it.", parameter);
        }

        var value = LauncherLines.Checked(name, parameter);
        return MenuNames.Refusal(value) is { } refusal ? throw new ArgumentException(refusal, parameter) : value;
    }

    // A name without the spaces at its ends, which the launchers show the same.
    private static string Trimmed(string name) => name.Trim(' ', '\t');

    // The most paths a PS2BBL entry may have in this menu: Extended's ten only when every one of its files is Extended's,
    // as a save writes the same entry into each; else PS2BBL's three. AddButton and Choices both take it, so a choice
    // offered always adds.
    private static int MostButtonPaths(StartupMenu menu, SetupSnapshot snapshot) =>
        menu.Paths.Count > 0 && menu.Paths.All(path => snapshot.File(path).Content is { } content && Ps2bblFile.Parse(content).Extended)
            ? ExtendedPaths
            : Ps2bblPaths;

    private static void Check(AddChoice choice, int most)
    {
        if (choice.Paths.Count == 0 || choice.Paths.Count > most)
        {
            throw new ArgumentException("An item starts one path or more, up to the launcher's own number.", nameof(choice));
        }

        foreach (var value in choice.Paths.Concat(choice.Args))
        {
            LauncherLines.Checked(value, nameof(choice));
            if (LauncherValue.Unparses(value))
            {
                throw new ArgumentException("Loadout Bay's guard couldn't read this value, and would then read none of the PS2's start-up.", nameof(choice));
            }
        }
    }

    private static IReadOnlyList<Slot> Sorted(IEnumerable<Slot> slots) => [.. slots.OrderBy(slot => Array.IndexOf(Ps2bblFile.Buttons, slot.Key))];

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private MenuSession With(IReadOnlyList<Slot> slots) => new(_context, slots, _moved, _nextId);

    private void Editable()
    {
        if (!CanEdit)
        {
            throw new InvalidOperationException(_context.Menu.ReadOnly ?? "Loadout changes nothing in " + _context.Menu.Title + ".");
        }
    }

    private Slot Editable(int index)
    {
        Editable();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _slots.Count);
        return _slots[index];
    }

    // A button a row may take: one of PS2BBL's, in its spelling, that starts nothing now.
    private void Free(string key)
    {
        if (!Ps2bblFile.Buttons.Contains(key, StringComparer.Ordinal))
        {
            throw new ArgumentException("That isn't one of PS2BBL's buttons.", nameof(key));
        }

        if (!FreeButtons.Contains(key, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(Ps2bblFile.ButtonName(key) + " starts something already.");
        }
    }

    private bool IsSeparator(Slot slot) => IsOsdMenu && slot.Name.StartsWith(SeparatorMark, StringComparison.Ordinal);

    // A name as the tab shows it: an OSDMenu separator's without its $!.
    private string Shown(string name) => IsOsdMenu && name.StartsWith(SeparatorMark, StringComparison.Ordinal) ? name[SeparatorMark.Length..] : name;

    // A name as Save's question names it: as shown, without the spaces at its end the launchers show the same.
    private string Display(string name) => Trimmed(Shown(name));

    private IReadOnlyList<string> PathsOf(Slot slot) =>
        slot.Added?.Paths ?? (IsButtons ? _context.Entries[slot.Origin].Paths : _context.Items[slot.Origin].Paths);

    // A row's arguments: a new item's only in an OSDMenu file, a new PS2BBL entry's none.
    private IReadOnlyList<string> ArgsOf(Slot slot) =>
        slot.Added is { } added ? (IsOsdMenu ? added.Args : [])
        : IsButtons ? _context.Entries[slot.Origin].Args : _context.Items[slot.Origin].Args;

    // A PS2BBL entry as the questions name it: Extended's name, else what its first path starts.
    private string What(ButtonEntry entry) => entry.Name ?? Short(entry.Paths[0], entry.Args, _context.Snapshot);

    private bool RemoveAllowed(int index) => CanEdit && (_refused.Value || !_refusals[index].Value);

    // Why row index can't be taken out, with the way that would let it go where there is one: "Loadout Bay could no longer
    // be started. Keep this item, or first set Apps (Applications Start Mode) to Manual or Auto on OPL's settings tab."
    private string RowRefusal(int index)
    {
        if (OldStarts.KeepsBay(_context.Snapshot) is not null)
        {
            // The row itself shows that it starts the one in the old partition, and its line is narrow.
            return Loadout.Files.FilesTexts.FinishFirst(OplMenus.NotesOf(_context.Snapshot, _context.Menu).Select(note => note.Button).FirstOrDefault(button => button is not null));
        }

        var keep = Refusal + (IsButtons ? "this button" : "this item");
        return keep + (OplAppsWouldDo(index) is { } turnOn ? ", or first " + turnOn + " on OPL's settings tab." : ".");
    }

    // The words for turning OPL's Apps tab on in the settings file OPL's tab shows ("set Apps (Applications Start Mode)
    // to Manual or Auto", "turn on Apps and Hard disk games"), when that would let row index go: Loadout Bay is in OPL's
    // Apps, the file is there and readable, and the PS2 with that file so and without the row keeps a way. Null otherwise.
    private string? OplAppsWouldDo(int index)
    {
        var snapshot = _context.Snapshot;
        if (!BayWays.BayIsInOplsApps(snapshot)
            || OplFiles.Choose(snapshot, OplBuilds.Of(snapshot)).Path is not { } settings
            || snapshot.File(settings).Content is not { } content
            || OplConfigText.Parse(content) is not { } text)
        {
            return null;
        }

        var values = OplSettings.Read(text, OplNumbering.Mixed);
        var hddOff = values.Hdd == OplStartMode.Off && OplFiles.PlaceOf(settings) != OplPlace.HardDisk;
        if (values.Apps != OplStartMode.Off && !hddOff)
        {
            return null;
        }

        List<KeyValuePair<string, string>> on = [KeyValuePair.Create(OplSettings.AppsKey, "1")];
        if (hddOff)
        {
            on.Add(KeyValuePair.Create(OplSettings.HddKey, "1"));
        }

        var files = FilesOf(Apply([.. _slots.Where((_, at) => at != index)], ordered: false));
        files[settings] = text.With(on);
        if (BayWays.Refuses(snapshot, files))
        {
            return null;
        }

        return values.Apps == OplStartMode.Off && !hddOff ? "set Apps (Applications Start Mode) to Manual or Auto"
            : values.Apps == OplStartMode.Off ? "turn on Apps and Hard disk games"
            : "turn on Hard disk games";
    }

    // Remove of a row is judged only when its lines may matter to a way (BayWays.MayMatter, from the values BayWays reads:
    // its paths, and its name and arguments as the hard disk proof): taking out any other changes nothing Refuses judges.
    private bool RefusesWithout(int index) =>
        CanEdit && BayWays.MayMatter(_context.Snapshot, PathsOf(_slots[index]), OthersOf(_slots[index]))
        && BayWays.Refuses(_context.Snapshot, FilesOf(Apply([.. _slots.Where((_, at) => at != index)], ordered: false)));

    // The values of a row's other lines: a menu item's name and arguments, PS2BBL Extended's NAME_ and ARG_ lines.
    private IEnumerable<string> OthersOf(Slot slot)
    {
        if (!IsButtons)
        {
            return [slot.Name, .. ArgsOf(slot)];
        }

        if (slot.Origin < 0)
        {
            return [];
        }

        var entry = _context.Entries[slot.Origin];
        return entry.Name is { } name ? [name, .. entry.Args] : entry.Args;
    }

    private Dictionary<string, byte[]?> FilesOf(IReadOnlyList<EditedFile> edited)
    {
        var files = new Dictionary<string, byte[]?>();
        for (var at = 0; at < edited.Count; at++)
        {
            files[_context.Menu.Paths[at]] = edited[at].Menu?.ToBytes() ?? edited[at].Buttons!.ToBytes();
        }

        return files;
    }

    // Each file as read with these rows (see the remarks); without the order, for the refusals, which no order changes.
    private IReadOnlyList<EditedFile> Apply(IReadOnlyList<Slot> slots, bool ordered)
    {
        if (!CanEdit)
        {
            return [];
        }

        return IsButtons
            ? [.. _context.ButtonFiles.Select(file => new EditedFile(null, ApplyButtons(file, slots)))]
            : [.. _context.MenuFiles.Select(file => new EditedFile(ApplyMenu(file, slots, ordered), null))];
    }

    private static MenuFile ApplyMenu(MenuFile read, IReadOnlyList<Slot> slots, bool ordered)
    {
        var kept = slots.Where(slot => slot.Origin >= 0).Select(slot => slot.Origin).ToHashSet();
        var file = read;
        for (var index = read.Items.Count - 1; index >= 0; index--)
        {
            if (!kept.Contains(index))
            {
                file = file.Remove(index);
            }
        }

        // The file's items now, by row id: those kept, in the order read (a row read has its index as its id), then the new.
        var order = Enumerable.Range(0, read.Items.Count).Where(kept.Contains).ToList();
        foreach (var slot in slots.Where(slot => slot.Origin >= 0 && slot.Name != read.Items[slot.Origin].Name))
        {
            file = file.Rename(order.IndexOf(slot.Origin), slot.Name);
        }

        // A new item goes where the file puts it, above the items numbered 98 to 100 at the bottom.
        foreach (var slot in slots.Where(slot => slot.Origin < 0))
        {
            var at = file.AddsAt;
            file = file.Add(slot.Name, slot.Added!.Paths, slot.Added.Args);
            order.Insert(at, slot.Id);
        }

        for (var place = 0; ordered && place < slots.Count; place++)
        {
            var at = order.IndexOf(slots[place].Id);
            if (at != place)
            {
                file = file.Move(at, place);
                order.RemoveAt(at);
                order.Insert(place, slots[place].Id);
            }
        }

        return file.Strict ? file : throw new InvalidOperationException(Unsafe);
    }

    private static Ps2bblFile ApplyButtons(Ps2bblFile read, IReadOnlyList<Slot> slots)
    {
        var entries = read.Entries;
        var kept = slots.Where(slot => slot.Origin >= 0).ToList();
        var file = read;
        for (var index = 0; index < entries.Count; index++)
        {
            if (!kept.Exists(slot => slot.Origin == index))
            {
                file = file.Remove(entries[index].Key);
            }
        }

        var moves = kept.Where(slot => entries[slot.Origin].Key != slot.Key).Select(slot => (From: entries[slot.Origin].Key, To: slot.Key)).ToList();
        while (moves.Count > 0)
        {
            var ready = moves.FindIndex(move => !file.Entries.Any(entry => entry.Key == move.To));
            if (ready >= 0)
            {
                file = file.ChangeButton(moves[ready].From, moves[ready].To);
                moves.RemoveAt(ready);
                continue;
            }

            // Buttons swapped: one entry waits on a free button, which there is, as the session moved them one at a time.
            var free = file.FreeKeys.Count > 0 ? file.FreeKeys[0] : throw new InvalidOperationException(Unsafe);
            file = file.ChangeButton(moves[0].From, free);
            moves[0] = (free, moves[0].To);
        }

        foreach (var slot in slots.Where(slot => slot.Origin < 0))
        {
            file = file.Add(slot.Key, slot.Added!.Paths);
        }

        return file.Strict ? file : throw new InvalidOperationException(Unsafe);
    }

    private List<MenuRow> RowsNow()
    {
        var moved = _changes.Value.Moved;
        var snapshot = _context.Snapshot;
        var rows = new List<MenuRow>(_slots.Count);
        for (var index = 0; index < _slots.Count; index++)
        {
            var slot = _slots[index];
            var paths = PathsOf(slot);
            var args = ArgsOf(slot);
            var enabled = RemoveAllowed(index);
            var why = enabled || !CanEdit ? string.Empty : RowRefusal(index);
            if (IsButtons)
            {
                var entry = slot.Origin >= 0 ? _context.Entries[slot.Origin] : null;
                var words = MenuTargets.Starts(paths, args, snapshot, Ps2bbl);
                List<string> tip = [];
                if (slot.Key == AutoKey)
                {
                    tip.Add(AutoTip);
                }

                if (entry?.Name is not null)
                {
                    tip.Add(words);
                }

                var gone = MenuTargets.Missing(paths, snapshot);
                if (gone)
                {
                    tip.Insert(0, MenuTargets.MissingAdvice(Ps2bbl));
                }

                tip.AddRange(paths);
                rows.Add(new MenuRow(Ps2bblFile.ButtonName(slot.Key), entry?.Name ?? words, string.Join("\n", tip), entry is null || moved.Contains(slot.Id), false, enabled, why) { Missing = gone });
                continue;
            }

            var separator = IsSeparator(slot);
            var changed = slot.Origin < 0 || slot.Name != _context.Items[slot.Origin].Name || moved.Contains(slot.Id);
            var starts = separator ? string.Empty : MenuTargets.Starts(paths, args, snapshot, _context.Menu.Launcher);
            var launcher = _context.Menu.Launcher;
            var absent = !separator && MenuTargets.Missing(paths, snapshot);
            var own = absent && slot.Origin >= 0 && MenuTargets.IsLaunchersOwn(paths, launcher);
            var pathLines = string.Join("\n", paths);
            var tooltip = own ? MenuTargets.OwnAdvice(launcher) + "\n" + pathLines : absent ? MenuTargets.MissingAdvice(launcher) + "\n" + pathLines : pathLines;
            rows.Add(new MenuRow(Shown(slot.Name), own ? MenuTargets.OwnNotThere : starts, tooltip, changed, separator, enabled, why) { Missing = absent && !own, OwnNotThere = own });
        }

        return rows;
    }

    private ChangeSet ChangesNow()
    {
        var snapshot = _context.Snapshot;
        var oplGone = _context.StartedOpl && !_slots.Any(slot => !IsSeparator(slot) && PathsOf(slot).Any(path => StartsOpl(snapshot, path)));
        var kept = _slots.Where(slot => slot.Origin >= 0).Select(slot => slot.Origin).ToHashSet();
        return IsButtons ? ButtonChanges(kept, oplGone) : MenuChanges(kept, oplGone);
    }

    private ChangeSet MenuChanges(HashSet<int> kept, bool oplGone)
    {
        var items = _context.Items;
        var moved = MovedRows();
        List<string> renamed = [], moves = [], removed = [], added = [];
        for (var place = 0; place < _slots.Count; place++)
        {
            var slot = _slots[place];
            if (slot.Origin < 0)
            {
                // Another program is named with what it starts, as its name alone says nothing of its paths.
                added.Add("Added: " + Display(slot.Name) + (slot.Added is { IsAnotherProgram: true } another ? " · starts " + Words(another.Paths) : string.Empty));
                continue;
            }

            if (slot.Name != items[slot.Origin].Name)
            {
                renamed.Add("Renamed: " + Display(items[slot.Origin].Name) + Arrow + Display(slot.Name));
            }

            if (moved.Contains(slot.Id))
            {
                moves.Add("Moved: " + Display(slot.Name) + ", now " + Ordinal(place + 1));
            }
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (!kept.Contains(index))
            {
                var lost = oplGone && !items[index].IsSeparator && items[index].Paths.Any(path => StartsOpl(_context.Snapshot, path));
                removed.Add("Removed: " + Display(items[index].Name) + (lost ? " · no menu item starts OPL after this" : StillStarts(items[index].Paths)));
            }
        }

        return new ChangeSet([.. renamed, .. moves, .. removed, .. added], moved, oplGone);
    }

    // For a removed item or entry that starts Loadout Bay, the ways to start it that remain after the save: " · it still
    // starts from OPL's Apps tab"; empty for another, or with none left.
    private string StillStarts(IReadOnlyList<string> paths)
    {
        if (!paths.Any(path => BayWays.NamesBay(_context.Snapshot, path)))
        {
            return string.Empty;
        }

        // The files as the save writes them (Files() counts the changes this is part of).
        var left = BayWays.Remaining(_context.Snapshot, FilesOf(_edited.Value));
        return left.Count switch
        {
            0 => string.Empty,
            1 => " · it still starts from " + left[0],
            _ => " · it still starts from " + string.Join(", ", left.Take(left.Count - 1)) + " and " + left[^1],
        };
    }

    private ChangeSet ButtonChanges(HashSet<int> kept, bool oplGone)
    {
        var entries = _context.Entries;
        string Lost(ButtonEntry entry) =>
            oplGone && entry.Paths.Any(path => StartsOpl(_context.Snapshot, path)) ? " · no button starts OPL after this" : string.Empty;

        List<string> added = [], moves = [], removed = [], replaced = [];
        var moved = new HashSet<int>();
        var given = new HashSet<int>();
        foreach (var slot in _slots)
        {
            if (slot.Origin >= 0)
            {
                var entry = entries[slot.Origin];
                if (entry.Key != slot.Key)
                {
                    moved.Add(slot.Id);
                    moves.Add("Moved: " + What(entry) + " from " + Ps2bblFile.ButtonName(entry.Key) + " to " + Ps2bblFile.ButtonName(slot.Key));
                }

                continue;
            }

            // A button whose entry went, given another app: one change.
            var gone = Enumerable.Range(0, entries.Count).FirstOrDefault(index => !kept.Contains(index) && entries[index].Key == slot.Key, -1);
            if (gone >= 0)
            {
                given.Add(gone);
                replaced.Add(Ps2bblFile.ButtonName(slot.Key) + ": " + What(entries[gone]) + Arrow + slot.Added!.Name + Lost(entries[gone]));
            }
            else
            {
                added.Add("Added: " + slot.Added!.Name + " on " + Ps2bblFile.ButtonName(slot.Key));
            }
        }

        for (var index = 0; index < entries.Count; index++)
        {
            if (!kept.Contains(index) && !given.Contains(index))
            {
                var lost = Lost(entries[index]);
                removed.Add("Removed: " + What(entries[index]) + " on " + Ps2bblFile.ButtonName(entries[index].Key) + (lost.Length > 0 ? lost : StillStarts(entries[index].Paths)));
            }
        }

        return new ChangeSet([.. added, .. moves, .. removed, .. replaced], moved, oplGone);
    }

    // The rows read that count as moved: those out of the longest run kept in the order read; of runs as long, the one
    // with the fewest rows the user moved, so a row moved past another is the one that moved.
    private HashSet<int> MovedRows()
    {
        var kept = _slots.Where(slot => slot.Origin >= 0).ToList();
        var length = new int[kept.Count];
        var still = new int[kept.Count];
        var back = new int[kept.Count];
        var best = -1;
        for (var at = 0; at < kept.Count; at++)
        {
            var own = _moved.Contains(kept[at].Id) ? 0 : 1;
            (length[at], still[at], back[at]) = (1, own, -1);
            for (var before = 0; before < at; before++)
            {
                if (kept[before].Origin < kept[at].Origin && (length[before] + 1, still[before] + own).CompareTo((length[at], still[at])) > 0)
                {
                    (length[at], still[at], back[at]) = (length[before] + 1, still[before] + own, before);
                }
            }

            if (best < 0 || (length[at], still[at]).CompareTo((length[best], still[best])) > 0)
            {
                best = at;
            }
        }

        var run = new HashSet<int>();
        for (var at = best; at >= 0; at = back[at])
        {
            run.Add(kept[at].Id);
        }

        return [.. kept.Where(slot => !run.Contains(slot.Id)).Select(slot => slot.Id)];
    }

    // A row: its id, the item or entry it was read as (its index as read; -1 for a new one), its name (a menu's) or
    // button (PS2BBL's), and what a new one starts.
    private sealed record Slot(int Id, int Origin, string Name, string Key, AddChoice? Added);

    // A file as a save would write it: a menu, or PS2BBL's buttons.
    private sealed record EditedFile(MenuFile? Menu, Ps2bblFile? Buttons);

    // The changes as Save's question names them, the rows that count as moved, and whether no item starts OPL after them.
    private sealed record ChangeSet(IReadOnlyList<string> Items, IReadOnlySet<int> Moved, bool OplGone);

    // What every session of one menu, of one read, shares: the menu and the PS2, its files as read, and what the rules need.
    private sealed class Context
    {
        private readonly Lazy<bool> _noWayNow;

        private readonly Lazy<bool> _startedOpl;

        public Context(StartupMenu menu, SetupSnapshot snapshot)
        {
            Menu = menu;
            Snapshot = snapshot;
            var contents = menu.Paths.Select(path => snapshot.File(path).Content).ToList();
            var whole = contents.Count > 0 && contents.TrueForAll(content => content is not null);
            if (menu.IsButtons)
            {
                ButtonFiles = whole ? [.. contents.Select(content => Ps2bblFile.Parse(content!))] : [];
                Entries = ButtonFiles.Count > 0 ? ButtonFiles[0].Entries : menu.Buttons?.Entries ?? [];
                CanEdit = menu.ReadOnly is null && ButtonFiles.Count > 0 && ButtonFiles.All(file => file.Strict)
                    && ButtonFiles.Skip(1).All(file => SameEntries(ButtonFiles[0], file));
                MostButtonPaths = MenuSession.MostButtonPaths(menu, snapshot);
                Read = [.. Entries.Select((entry, index) => new Slot(index, index, string.Empty, entry.Key, null))];
            }
            else
            {
                MenuFiles = whole && menu.Family is { } family ? [.. contents.Select(content => MenuFile.Parse(family, content!))] : [];
                Items = MenuFiles.Count > 0 ? MenuFiles[0].Items : menu.Menu?.Items ?? [];
                CanEdit = menu.ReadOnly is null && MenuFiles.Count > 0 && MenuFiles.All(file => file.Strict)
                    && MenuFiles.Skip(1).All(file => MenuFiles[0].SameItems(file));
                Capacity = MenuFiles.Count > 0 ? MenuFiles[0].Capacity : 0;
                Read = [.. Items.Select((item, index) => new Slot(index, index, item.Name, string.Empty, null))];
            }

            BayOnHardDisk = BayWays.BayIsInOplsApps(snapshot);
            _noWayNow = new Lazy<bool>(() => !BayWays.Any(snapshot));
            IEnumerable<IReadOnlyList<string>> started = menu.IsButtons
                ? Entries.Select(entry => entry.Paths)
                : Items.Where(item => !item.IsSeparator).Select(item => item.Paths);
            _startedOpl = new Lazy<bool>(() => started.Any(paths => paths.Any(path => StartsOpl(snapshot, path))));
        }

        public StartupMenu Menu { get; }

        public SetupSnapshot Snapshot { get; }

        // Each of the menu's files as read, in its Paths' order; none when one wasn't read.
        public IReadOnlyList<MenuFile> MenuFiles { get; } = [];

        public IReadOnlyList<Ps2bblFile> ButtonFiles { get; } = [];

        // The items or buttons as read: the first file's, or for one that wasn't read whole, those Loadout could read.
        public IReadOnlyList<MenuItem> Items { get; } = [];

        public IReadOnlyList<ButtonEntry> Entries { get; } = [];

        // The rows as read.
        public IReadOnlyList<Slot> Read { get; }

        public bool CanEdit { get; }

        // The most paths a PS2BBL entry may have here (MostButtonPaths).
        public int MostButtonPaths { get; }

        // The most items the menu holds.
        public int Capacity { get; }

        public bool BayOnHardDisk { get; }

        // No way to start Loadout Bay on the PS2 as read.
        public bool NoWayNow => _noWayNow.Value;

        // An item or button as read starts an OPL.
        public bool StartedOpl => _startedOpl.Value;

        private static bool SameEntries(Ps2bblFile one, Ps2bblFile other) =>
            one.Entries.Count == other.Entries.Count && one.Entries.Zip(other.Entries).All(pair =>
                pair.First.Key == pair.Second.Key && pair.First.Name == pair.Second.Name
                && pair.First.Paths.SequenceEqual(pair.Second.Paths, StringComparer.Ordinal)
                && pair.First.Args.SequenceEqual(pair.Second.Args, StringComparer.Ordinal));
    }
}
