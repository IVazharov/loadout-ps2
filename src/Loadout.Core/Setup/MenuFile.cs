namespace Loadout.Setup;

/// <summary>
/// The launchers whose start-up menu Loadout reads and changes: FreeMcBoot, Free HDBoot and FunTuna (FreeMcBoot 1.8's
/// launcher with its own file names) by FreeMcBoot's rules, OSDMenu (HOSDMenu on the hard disk) by its own.
/// </summary>
public enum MenuFamily
{
    /// <summary>FreeMcBoot's <c>FREEMCB.CNF</c>.</summary>
    FreeMcBoot,

    /// <summary>Free HDBoot's <c>FREEHDB.CNF</c>.</summary>
    FreeHdBoot,

    /// <summary>FunTuna's <c>FUNTUNA.CNF</c>.</summary>
    FunTuna,

    /// <summary>OSDMenu's <c>OSDMENU.CNF</c>, on a memory card or, for HOSDMenu, on the hard disk.</summary>
    OsdMenu,
}

/// <summary>
/// An item of a launcher's menu: its number (the n of <c>name_OSDSYS_ITEM_n</c>), its name, the paths it starts, in the
/// order the launcher tries them (empty ones left out), and its arguments, one <c>arg_OSDSYS_ITEM_n</c> line each.
/// </summary>
public sealed record MenuItem(int Number, string Name, IReadOnlyList<string> Paths, IReadOnlyList<string> Args)
{
    /// <summary>True for OSDMenu's inactive separator, a name starting with <c>$!</c>, which starts nothing.</summary>
    public bool IsSeparator { get; init; }
}

/// <summary>
/// A launcher's settings file as its menu: the items read line by line by that launcher's own rules, and changed
/// (renamed, moved, removed, added) one at a time, each change a new <see cref="MenuFile"/>, without touching any line
/// that isn't an item's: the launcher's other options, its <c>LK_\u2026</c> buttons and comments stay byte for byte and in
/// their place. Text is Latin-1, byte for byte.
/// </summary>
/// <remarks>
/// <para>
/// What the launchers read (Setup/SetupFixtures/SOURCES.txt in the tests cites their sources by line), besides the lines
/// <see cref="LauncherLines"/> reads for every launcher:
/// </para>
/// <list type="bullet">
/// <item>FreeMcBoot 1.8 (TnA-Plastic/FreeMcBoot launcher2/launcher2.c; FunTuna's launcher2.c is the same) compares each key
/// with strcmp against <c>name_OSDSYS_ITEM_%d</c> and <c>path%1d_OSDSYS_ITEM_%d</c>, items 1 to 100 and paths 1 to 3, so
/// <c>name_OSDSYS_ITEM_01</c>, <c>Name_OSDSYS_ITEM_1</c>, <c>path4_\u2026</c> and item 101 are no items to it; a key read again
/// replaces the first; it shows its items by number, an item only with a name and a path, and its menu only while
/// <c>hacked_OSDSYS</c> is set. Its buttons are <c>LK_&lt;Button&gt;_E1</c> to <c>E3</c> in its mixed case (LK_ID). Free
/// HDBoot and FreeMcBoot 1.9x are closed source; their files are the same.</item>
/// <item>OSDMenu (pcm720/OSDMenu): its patcher (patcher/src/settings.c) makes an item of each <c>name_OSDSYS_ITEM_</c> line
/// with a value, in the file's line order, up to 200, and reads <c>OSDSYS_custom_menu</c> (on unless 0); its launcher
/// (launcher/src/handler_osdm.c) takes as an item's path every line that starts <c>path</c> and as its argument every line
/// that starts <c>arg</c> whose key's number, after its last <c>_</c>, is the item's, in their order.</item>
/// </list>
/// <para>
/// So the file is <see cref="Strict"/>, the only kind Loadout changes, when <see cref="LauncherLines"/> reads every line,
/// every key that looks like an item's is one in that launcher's exact spelling, numbered 1 to <see cref="Capacity"/>
/// with no leading zero (FreeMcBoot's family: <c>name_</c>, <c>path1_</c> to <c>path3_</c> and <c>arg_</c>; OSDMenu:
/// <c>name_</c>, any <c>path\u2026_</c> and <c>arg_</c>, a path or argument line not indented), each item has one name line
/// with a value, and in FreeMcBoot's family no path key twice. An item's lines are wherever they are in the file; every
/// key ending in <c>_OSDSYS_ITEM_&lt;n&gt;</c> is item n's and goes with it.
/// </para>
/// </remarks>
public sealed class MenuFile
{
    private const string Marker = "_OSDSYS_ITEM_";

    private const string NameHead = "name";

    private const string ArgHead = "arg";

    private const string PathHead = "path";

    // FreeMcBoot 1.8's NEWITEMS, and FunTuna's; OSDMenu's CUSTOM_ITEMS.
    private const int FreeMcBootItems = 100;

    private const int OsdMenuItems = 200;

    private const int FreeMcBootPaths = 3;

    // Free HDBoot 1.966 numbers its last three items 98 to 100, to keep them at the bottom.
    private const int Bottom = 98;

    // FreeMcBoot 1.8's LK_ID (launcher2.c), the buttons of its LK_<button>_E1 to E3 keys.
    private static readonly string[] FreeMcBootButtons =
        ["Auto", "Select", "L3", "R3", "Start", "Up", "Right", "Down", "Left", "L2", "R2", "L1", "R1", "Triangle", "Circle", "Cross", "Square"];

    private readonly LauncherLines _lines;

    // Each item's lines, as Items orders them.
    private readonly IReadOnlyList<ItemLines> _itemLines;

    private MenuFile(
        MenuFamily family, LauncherLines lines, bool strict, IReadOnlyList<MenuItem> items, IReadOnlyList<ItemLines> itemLines,
        bool switchedOff, bool namesHardDisk, IReadOnlyList<string> buttonTargets)
    {
        Family = family;
        _lines = lines;
        Strict = strict;
        Items = items;
        _itemLines = itemLines;
        SwitchedOff = switchedOff;
        NamesHardDisk = namesHardDisk;
        ButtonTargets = buttonTargets;
    }

    /// <summary>The launcher whose rules read the file.</summary>
    public MenuFamily Family { get; }

    /// <summary>
    /// True when Loadout reads every line of the file by its launcher's rules (see the remarks): only then do the changes
    /// and <see cref="ToBytes"/> work.
    /// </summary>
    public bool Strict { get; }

    /// <summary>
    /// The items, in the order the launcher shows them: by number for FreeMcBoot, Free HDBoot and FunTuna, by the order of
    /// their name lines for OSDMenu. In a file that isn't <see cref="Strict"/>, those Loadout could read: up to the first
    /// line the launchers stop at, and only items with a name.
    /// </summary>
    public IReadOnlyList<MenuItem> Items { get; }

    /// <summary>
    /// True when the launcher's settings keep its menu from showing: FreeMcBoot's family's <c>hacked_OSDSYS</c> not 1
    /// (off when it isn't there), OSDMenu's <c>OSDSYS_custom_menu = 0</c> (on when it isn't there).
    /// </summary>
    public bool SwitchedOff { get; }

    /// <summary>The most items the menu holds: 100, OSDMenu's 200.</summary>
    public int Capacity => CapacityOf(Family);

    /// <summary>True when the menu holds <see cref="Capacity"/> items, so none can be added.</summary>
    public bool IsFull => Items.Count >= Capacity;

    /// <summary>
    /// Where in <see cref="Items"/> a new item goes (<see cref="Add"/>): above the items numbered 98 to 100 at the bottom
    /// of a menu shown by number (FreeMcBoot's, Free HDBoot's, FunTuna's), which Free HDBoot numbers so to keep them
    /// there; else, as for OSDMenu, at the end.
    /// </summary>
    public int AddsAt => Family == MenuFamily.OsdMenu ? Items.Count : Items.Count(item => item.Number < Bottom);

    /// <summary>True when some <c>key = value</c> line's value names the hard disk (<c>hdd0:</c>), as proof that the launcher can start from there.</summary>
    public bool NamesHardDisk { get; }

    /// <summary>
    /// What the launcher's buttons start: the values of its <c>LK_&lt;Button&gt;_E1</c> to <c>E3</c> lines in FreeMcBoot's
    /// spelling, each key's last, empty ones left out. None for OSDMenu, whose file has no buttons.
    /// </summary>
    public IReadOnlyList<string> ButtonTargets { get; }

    /// <summary>
    /// The launcher's buttons as it tries them: each button of FreeMcBoot's spelling that starts something, in launcher2.c's
    /// LK_ID order (<c>Auto</c>, <c>Select</c> and on to <c>Square</c>), with its <c>E1</c> to <c>E3</c> values in that
    /// order, each key's last, empty ones left out. None for OSDMenu.
    /// </summary>
    public IReadOnlyList<ButtonEntry> Buttons { get; private init; } = [];

    /// <summary>The file read by <paramref name="family"/>'s rules. Never throws for what the bytes hold.</summary>
    public static MenuFile Parse(MenuFamily family, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lines = LauncherLines.Read(content);
        var osdMenu = family == MenuFamily.OsdMenu;
        var strict = lines.Clean;
        var found = new Dictionary<int, List<(int Line, string Head)>>();
        var buttons = new Dictionary<string, string>(StringComparer.Ordinal);
        string? menuSwitch = null;
        var namesHardDisk = false;
        for (var index = 0; index < lines.Lines.Count; index++)
        {
            var line = lines.Lines[index];
            if (line.Key is not { } key)
            {
                continue;
            }

            namesHardDisk |= line.Value.Contains("hdd0:", StringComparison.OrdinalIgnoreCase);
            if (index >= lines.Stop)
            {
                continue;
            }

            if (ItemKey(family, key) is { } item)
            {
                // OSDMenu's launcher finds an item's path and arg lines by their first bytes, so it doesn't read an indented one.
                strict &= !(osdMenu && item.Head != NameHead && line.Indented);
                if (!found.TryGetValue(item.Number, out var own))
                {
                    found[item.Number] = own = [];
                }

                own.Add((index, item.Head));
            }
            else if (LooksLikeItemKey(osdMenu, key))
            {
                strict = false;
            }
            else if (key == (osdMenu ? "OSDSYS_custom_menu" : "hacked_OSDSYS"))
            {
                menuSwitch = line.Value;
            }
            else if (!osdMenu && IsFreeMcBootButton(key))
            {
                buttons[key] = line.Value;
            }
        }

        var items = new List<(int Order, MenuItem Item, ItemLines Lines)>();
        foreach (var (number, own) in found)
        {
            // An item without a name no launcher shows; a name twice FreeMcBoot reads as its last, OSDMenu as two items.
            var names = own.Where(part => part.Head == NameHead).ToList();
            strict &= names.Count == 1;
            if (names.Count == 0 || lines.Lines[names[^1].Line].Value is not { Length: > 0 } name)
            {
                strict = false;
                continue;
            }

            var pathLines = own.Where(part => part.Head.StartsWith(PathHead, StringComparison.Ordinal)).ToList();
            var byHead = pathLines.GroupBy(part => part.Head, StringComparer.Ordinal).ToList();
            strict &= osdMenu || byHead.All(head => head.Count() == 1);
            var paths = osdMenu
                ? pathLines.Select(part => lines.Lines[part.Line].Value)
                : byHead.OrderBy(head => head.Key, StringComparer.Ordinal).Select(head => lines.Lines[head.Last().Line].Value);
            var args = own.Where(part => part.Head == ArgHead).Select(part => lines.Lines[part.Line].Value);
            var menuItem = new MenuItem(number, name, [.. paths.Where(path => path.Length > 0)], [.. args.Where(arg => arg.Length > 0)])
            {
                IsSeparator = osdMenu && name.StartsWith("$!", StringComparison.Ordinal),
            };
            items.Add((osdMenu ? names[0].Line : number, menuItem, new ItemLines(names[^1].Line, own)));
        }

        items.Sort((one, other) => one.Order.CompareTo(other.Order));
        var switchedOff = osdMenu
            ? menuSwitch is not null && LauncherLines.Atoi(menuSwitch) == 0
            : menuSwitch is null || LauncherLines.Atoi(menuSwitch) != 1;
        return new MenuFile(
            family, lines, strict, [.. items.Select(item => item.Item)], [.. items.Select(item => item.Lines)], switchedOff, namesHardDisk,
            [.. buttons.Values.Where(value => value.Length > 0)])
        {
            Buttons = [.. FreeMcBootButtons
                .Select(button => new ButtonEntry(
                    button,
                    [.. Enumerable.Range(1, FreeMcBootPaths).Select(entry => buttons.GetValueOrDefault("LK_" + button + "_E" + entry)).OfType<string>().Where(value => value.Length > 0)],
                    null,
                    []))
                .Where(button => button.Paths.Count > 0)],
        };
    }

    /// <summary>
    /// The number a new item takes in a file of <paramref name="family"/>'s launcher, by the item numbers the file has, for
    /// Add item\u2026 and the Apps page's "add Loadout Bay to the menu" (<c>LauncherConfigs.AddBayEntry</c>) alike, no other
    /// item's number changing. For OSDMenu and HOSDMenu, which show the items in their lines' order and hold 200: the one
    /// after the highest while that is 200 or less, else the first free one from 1 (<see cref="FirstFreeNumber"/>); null
    /// only when none is free. For FreeMcBoot, Free HDBoot and FunTuna, which show them by number: the one after the
    /// highest below 98, so the new item comes after the others and above those Free HDBoot numbers 98 to 100 to keep them
    /// at the bottom; null when that one is taken too (97 and 98 are).
    /// </summary>
    public static int? NewNumber(MenuFamily family, IEnumerable<int> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var taken = numbers.ToHashSet();
        if (family == MenuFamily.OsdMenu)
        {
            var after = taken.DefaultIfEmpty(0).Max() + 1;
            return after <= OsdMenuItems ? after : FirstFreeNumber(family, taken);
        }

        var next = taken.Where(number => number < Bottom).DefaultIfEmpty(0).Max() + 1;
        return taken.Contains(next) ? null : next;
    }

    /// <summary>
    /// The first number from 1 that none of <paramref name="numbers"/> takes, up to the most items
    /// <paramref name="family"/>'s menu holds (200 for OSDMenu, else 100, so below 98 while one is free there); null when
    /// every one is taken.
    /// </summary>
    internal static int? FirstFreeNumber(MenuFamily family, IEnumerable<int> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var taken = numbers.ToHashSet();
        for (var number = 1; number <= CapacityOf(family); number++)
        {
            if (!taken.Contains(number))
            {
                return number;
            }
        }

        return null;
    }

    /// <summary>
    /// A new item's lines as Loadout writes them, without their line ends: <c>name_OSDSYS_ITEM_9 = Loadout Bay</c>, then
    /// <c>path1_</c>, <c>path2_</c>\u2026 and one <c>arg_</c> line for each of <paramref name="args"/>.
    /// </summary>
    internal static IEnumerable<string> NewItemLines(int number, string name, IReadOnlyList<string> paths, IReadOnlyList<string> args) =>
        [
            LauncherLines.Pair(NameHead + Marker + number, name),
            .. paths.Select((path, at) => LauncherLines.Pair(PathHead + (at + 1) + Marker + number, path)),
            .. args.Select(arg => LauncherLines.Pair(ArgHead + Marker + number, arg)),
        ];

    /// <summary>The file with item <paramref name="index"/>'s name line changed to <paramref name="name"/>, every other line as it was.</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    /// <exception cref="ArgumentException">A name with a line break or another character the file can't hold, or none.</exception>
    public MenuFile Rename(int index, string name)
    {
        var item = Editable(index);
        var value = LauncherLines.Checked(name, nameof(name));
        if (value == item.Name)
        {
            return this;
        }

        var nameLine = _itemLines[index].NameLine;
        return With([.. Enumerable.Range(0, _lines.Lines.Count)
            .Select(line => line == nameLine ? new LinePiece(line, LauncherLines.Pair(NameHead + Marker + item.Number, value)) : LinePiece.Kept(line))]);
    }

    /// <summary>The file without item <paramref name="index"/>: every line of it goes (its name, its paths, its arguments), the other items keep their numbers.</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    public MenuFile Remove(int index)
    {
        Editable(index);
        var gone = _itemLines[index].Lines.Select(part => part.Line).ToHashSet();
        return With([.. Enumerable.Range(0, _lines.Lines.Count).Where(line => !gone.Contains(line)).Select(LinePiece.Kept)]);
    }

    /// <summary>
    /// The file with item <paramref name="index"/> moved to place <paramref name="to"/> in <see cref="Items"/>: the
    /// items numbered 1 to N in the new order and written as one block where the first item's first line was, each with
    /// all of its lines in their order; every other line stays, in its order. Items numbered 98 to 100 at the bottom
    /// (<see cref="AddsAt"/>) that stay there in their order keep their numbers and lines: only the items above them are
    /// numbered so, 1 to the count of them. A move into, out of or within them numbers every item.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    public MenuFile Move(int index, int to)
    {
        Editable(index);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, Items.Count);
        if (index == to)
        {
            return this;
        }

        var order = Enumerable.Range(0, Items.Count).ToList();
        order.RemoveAt(index);
        order.Insert(to, index);
        var above = AddsAt;
        return order.Skip(above).SequenceEqual(Enumerable.Range(above, Items.Count - above))
            ? Renumbered(order.Take(above).ToList(), null)
            : Renumbered(order, null);
    }

    /// <summary>
    /// The file with a new item in the menu: <c>name_</c> and <c>path1_</c>, <c>path2_</c>\u2026 lines, and for OSDMenu one
    /// <c>arg_</c> line for each argument (<paramref name="args"/> are left out in the other launchers' files, which never
    /// get a new <c>arg_</c> line), as <c>key = value</c> in the file's line ending, as
    /// <c>LauncherConfigs.AddBayEntry</c> writes them. It goes at <see cref="AddsAt"/>, above the items numbered 98 to 100
    /// at the bottom (for OSDMenu, at the end), with the number <see cref="NewNumber"/> gives, its lines at the end of the
    /// file, no other line changing. With no number left there in FreeMcBoot's, Free HDBoot's or FunTuna's file (97 and
    /// 98 taken), the items above the bottom ones are numbered from 1 as <see cref="Move"/> numbers them, the new one
    /// after them, and every item when the bottom ones' numbers are reached; OSDMenu's file always has a free number while
    /// it isn't full, so its items are never numbered again.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the menu is full.</exception>
    /// <exception cref="ArgumentException">
    /// No path, more than the three paths of FreeMcBoot's family, or a name, path or argument with a line break or another
    /// character the file can't hold.
    /// </exception>
    public MenuFile Add(string name, IReadOnlyList<string> paths, IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(args);
        CheckStrict();
        if (IsFull)
        {
            throw new InvalidOperationException("The menu holds " + Capacity + " items already.");
        }

        var value = LauncherLines.Checked(name, nameof(name));
        if (paths.Count == 0 || (Family != MenuFamily.OsdMenu && paths.Count > FreeMcBootPaths))
        {
            throw new ArgumentException("An item starts one path or more, up to the launcher's own number.", nameof(paths));
        }

        var checkedPaths = paths.Select(path => LauncherLines.Checked(path, nameof(paths))).ToList();
        var checkedArgs = Family == MenuFamily.OsdMenu ? args.Select(arg => LauncherLines.Checked(arg, nameof(args))).ToList() : [];
        var added = new NewLines(value, checkedPaths, checkedArgs);
        if (NewNumber(Family, Items.Select(item => item.Number)) is { } number)
        {
            return With([.. Enumerable.Range(0, _lines.Lines.Count).Select(LinePiece.Kept), .. NewItem(number, added)]);
        }

        // The items above the bottom ones, then the new one, numbered from 1; every item when that reaches the bottom ones.
        var at = AddsAt;
        List<int> above = [.. Enumerable.Range(0, at), -1];
        return at < Items.Count && at + 1 < Items[at].Number
            ? Renumbered(above, added)
            : Renumbered([.. above, .. Enumerable.Range(at, Items.Count - at)], added);
    }

    /// <summary>
    /// The file with item <paramref name="index"/> starting <paramref name="paths"/>, in this order: a line whose path stays
    /// keeps every byte, a changed one its key, its spaces and its ending; a path more takes the item's next free path line,
    /// or a new one right after its last path line, as that is written; path lines left over go. Every other line stays.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    /// <exception cref="ArgumentException">
    /// No path, an item without one, more than the three of FreeMcBoot's family, or a path the file can't hold.
    /// </exception>
    public MenuFile WithPaths(int index, IReadOnlyList<string> paths)
    {
        var item = Editable(index);
        var values = LauncherLines.Values(paths, item.Paths, nameof(paths));
        return values.SequenceEqual(item.Paths, StringComparer.Ordinal) ? this : Parse(Family, _lines.WithPaths(PathSlots(index, values.Count), values));
    }

    /// <summary>
    /// The file with item <paramref name="index"/>'s arguments, as many as it has, in place of those it has: only the
    /// changed ones' values change.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    /// <exception cref="ArgumentException">More or fewer arguments than the item has, or one the file can't hold.</exception>
    public MenuFile WithArgs(int index, IReadOnlyList<string> args)
    {
        var item = Editable(index);
        var values = LauncherLines.Values(args, item.Args, nameof(args));
        if (values.Count != item.Args.Count)
        {
            throw new ArgumentException("An item keeps as many arguments as it has.", nameof(args));
        }

        var lines = _itemLines[index].Lines.Where(part => part.Head == ArgHead && _lines.Lines[part.Line].Value.Length > 0).Select(part => part.Line).ToList();
        var changed = lines.Zip(values).Where(pair => _lines.Lines[pair.First].Value != pair.Second).ToDictionary(pair => pair.First, pair => pair.Second);
        return changed.Count == 0 ? this : With([.. Enumerable.Range(0, _lines.Lines.Count)
            .Select(line => changed.TryGetValue(line, out var value) ? new LinePiece(line, _lines.WithValue(line, value)) : LinePiece.Kept(line))]);
    }

    /// <summary>
    /// The file with <paramref name="button"/> (one of <see cref="Buttons"/>) starting <paramref name="paths"/>, its
    /// <c>LK_&lt;Button&gt;_E1</c> to <c>E3</c> lines changed as <see cref="WithPaths"/> changes an item's.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>.</exception>
    /// <exception cref="ArgumentException">A button that starts nothing, no path, more than three, or one the file can't hold.</exception>
    public MenuFile WithButtonPaths(string button, IReadOnlyList<string> paths)
    {
        var entry = ButtonOf(button);
        var values = LauncherLines.Values(paths, entry.Paths, nameof(paths));
        return values.SequenceEqual(entry.Paths, StringComparer.Ordinal) ? this : Parse(Family, _lines.WithPaths(ButtonSlots(button), values));
    }

    /// <summary>
    /// The file with item <paramref name="index"/> no longer starting <paramref name="paths"/>: its other paths move up into
    /// its first path lines, and the lines left over go; every other byte stays. The same file when it has none of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the item would start nothing.</exception>
    public MenuFile WithoutPaths(int index, IReadOnlyList<string> paths) =>
        LauncherLines.Without(Editable(index).Paths, paths) is { } left ? WithPaths(index, left) : this;

    /// <summary>The file with <paramref name="button"/> no longer starting <paramref name="paths"/>, as the other overload has it for an item.</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the button would start nothing.</exception>
    /// <exception cref="ArgumentException">A button that starts nothing.</exception>
    public MenuFile WithoutPaths(string button, IReadOnlyList<string> paths) =>
        LauncherLines.Without(ButtonOf(button).Paths, paths) is { } left ? WithButtonPaths(button, left) : this;

    /// <summary>The file's bytes: as they were read when nothing changed.</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, so it is never written.</exception>
    public byte[] ToBytes()
    {
        CheckStrict();
        return _lines.ToBytes();
    }

    /// <summary>
    /// Item <paramref name="index"/>'s lines (of <see cref="Items"/>) as the file has them, in its order: each key whole
    /// and its value as the launchers read it (<c>name_OSDSYS_ITEM_9</c>, <c>Loadout Bay</c>), for the Start-up menu tab's
    /// details, which only show them.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string>> LinesOf(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Items.Count);
        return [.. _itemLines[index].Lines.Select(part => part.Line).Order().Select(line => KeyValuePair.Create(_lines.Lines[line].Key!, _lines.Lines[line].Value))];
    }

    /// <summary>
    /// The file's lines that aren't an item's, up to the first line the launchers stop at, for the Start-up menu tab's
    /// details (P11), which only show them: every <c>key = value</c> line in the file's order (FreeMcBoot's family's
    /// <c>CNF_version</c>, <c>hacked_OSDSYS</c>, the <c>OSDSYS_…</c> options, the <c>LK_…</c> buttons; OSDMenu's options),
    /// the count of comment lines (blank lines aren't counted), and in a file that isn't <see cref="Strict"/> the first
    /// line that keeps it so, when Loadout can name it (<see cref="FileLines.FirstUnread"/>).
    /// </summary>
    internal FileLines OtherLines()
    {
        var osdMenu = Family == MenuFamily.OsdMenu;
        var first = Strict ? -1 : FileLines.FirstOf(_lines, index => _lines.Lines[index].Key is { } key && LooksLikeItemKey(osdMenu, key) && ItemKey(Family, key) is null);
        return FileLines.Of(_lines, key => ItemKey(Family, key) is null, first);
    }

    /// <summary>True when both menus have the same items in the same order: names, paths and arguments, whatever their numbers.</summary>
    public bool SameItems(MenuFile other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Items.Count == other.Items.Count && Items.Zip(other.Items).All(pair =>
            pair.First.Name == pair.Second.Name
            && pair.First.Paths.SequenceEqual(pair.Second.Paths, StringComparer.Ordinal)
            && pair.First.Args.SequenceEqual(pair.Second.Args, StringComparer.Ordinal));
    }

    // An item's key in its launcher's exact spelling: its head (name, path\u2026, arg) and number; null for any other.
    private static (string Head, int Number)? ItemKey(MenuFamily family, string key)
    {
        var at = key.IndexOf(Marker, StringComparison.Ordinal);
        if (at <= 0)
        {
            return null;
        }

        var osdMenu = family == MenuFamily.OsdMenu;
        var head = key[..at];
        var number = LauncherLines.Number(key[(at + Marker.Length)..], osdMenu ? OsdMenuItems : FreeMcBootItems);
        var known = head is NameHead or ArgHead
            || (osdMenu ? head.StartsWith(PathHead, StringComparison.Ordinal) : head is "path1" or "path2" or "path3");
        return number > 0 && known ? (head, number) : null;
    }

    // A key a launcher could take for an item's that isn't one in its exact spelling: one with _OSDSYS_ITEM_ in any case,
    // or for OSDMenu's launcher a path or arg key whose number after its last _ isn't 0.
    private static bool LooksLikeItemKey(bool osdMenu, string key)
    {
        if (key.Contains(Marker, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var last = key.LastIndexOf('_');
        return osdMenu && last >= 0 && (key.StartsWith(PathHead, StringComparison.Ordinal) || key.StartsWith(ArgHead, StringComparison.Ordinal))
            && LauncherLines.Atoi(key[(last + 1)..]) != 0;
    }

    private static int CapacityOf(MenuFamily family) => family == MenuFamily.OsdMenu ? OsdMenuItems : FreeMcBootItems;

    private static bool IsFreeMcBootButton(string key) =>
        key.StartsWith("LK_", StringComparison.Ordinal) && key.Length > 6 && key[^3..^1] == "_E" && key[^1] is '1' or '2' or '3'
        && FreeMcBootButtons.Contains(key[3..^3], StringComparer.Ordinal);

    private static List<LinePiece> NewItem(int number, NewLines added) =>
        [.. NewItemLines(number, added.Name, added.Paths, added.Args).Select(LinePiece.New)];

    // The items in this order (their places in Items; -1 the new one, whose lines are added), numbered 1 to N, as one
    // block where the first of their lines was; a line whose number stays is kept byte for byte, the others are written
    // again under their new number. The items left out of the order keep their lines and numbers.
    private MenuFile Renumbered(List<int> order, NewLines? added)
    {
        var block = new List<LinePiece>();
        for (var place = 0; place < order.Count; place++)
        {
            var number = place + 1;
            if (order[place] < 0)
            {
                block.AddRange(NewItem(number, added!));
                continue;
            }

            var item = Items[order[place]];
            foreach (var (line, head) in _itemLines[order[place]].Lines)
            {
                block.Add(number == item.Number ? LinePiece.Kept(line) : new LinePiece(line, LauncherLines.Pair(head + Marker + number, _lines.Lines[line].Value)));
            }
        }

        var itemLines = order.Where(index => index >= 0).SelectMany(index => _itemLines[index].Lines).Select(part => part.Line).ToHashSet();
        var first = itemLines.Count == 0 ? -1 : itemLines.Min();
        var pieces = new List<LinePiece>();
        for (var line = 0; line < _lines.Lines.Count; line++)
        {
            if (line == first)
            {
                pieces.AddRange(block);
            }

            if (!itemLines.Contains(line))
            {
                pieces.Add(LinePiece.Kept(line));
            }
        }

        if (first < 0)
        {
            pieces.AddRange(block);
        }

        return With(pieces);
    }

    private MenuFile With(IReadOnlyList<LinePiece> pieces) => Parse(Family, _lines.Join(pieces));

    private void CheckStrict()
    {
        if (!Strict)
        {
            throw new InvalidOperationException("Loadout can't read every line of this menu file, so it changes nothing in it.");
        }
    }

    // An item's path lines as its launcher tries them: path1 to path3 of FreeMcBoot's family, there or not; for OSDMenu, which
    // takes any path line in the file's order, those there and new ones up to count.
    private List<PathSlot> PathSlots(int index, int count)
    {
        var tail = Marker + Items[index].Number;
        var own = _itemLines[index].Lines.Where(part => part.Head.StartsWith(PathHead, StringComparison.Ordinal)).ToList();
        if (Family != MenuFamily.OsdMenu)
        {
            return [.. Enumerable.Range(1, FreeMcBootPaths).Select(number => new PathSlot(
                PathHead + number + tail, own.Where(part => part.Head == PathHead + number).Select(part => part.Line).DefaultIfEmpty(-1).First(), []))];
        }

        var slots = own.Select(part => new PathSlot(part.Head + tail, part.Line, [])).ToList();
        for (var number = own.Count + 1; slots.Count < count; number++)
        {
            if (!own.Exists(part => part.Head == PathHead + number))
            {
                slots.Add(new PathSlot(PathHead + number + tail, -1, []));
            }
        }

        return slots;
    }

    // A button's E1 to E3, there or not; a key there twice is its last line, as launcher2.c reads it.
    private List<PathSlot> ButtonSlots(string button) => [.. Enumerable.Range(1, FreeMcBootPaths).Select(entry =>
    {
        var key = "LK_" + button + "_E" + entry;
        var lines = Enumerable.Range(0, _lines.Lines.Count).Where(line => _lines.Lines[line].Key == key).ToList();
        return new PathSlot(key, lines.Count == 0 ? -1 : lines[^1], lines.Count == 0 ? [] : lines[..^1]);
    })];

    private ButtonEntry ButtonOf(string button)
    {
        CheckStrict();
        return Buttons.FirstOrDefault(entry => entry.Key == button) ?? throw new ArgumentException("That button starts nothing.", nameof(button));
    }

    private MenuItem Editable(int index)
    {
        CheckStrict();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Items.Count);
        return Items[index];
    }

    // An item's lines in the file's order, each with its key's head (name, path\u2026, arg), and its name line.
    private sealed record ItemLines(int NameLine, IReadOnlyList<(int Line, string Head)> Lines);

    // A new item's name, paths and arguments, checked as a line takes them.
    private sealed record NewLines(string Name, IReadOnlyList<string> Paths, IReadOnlyList<string> Args);
}
