using System.Globalization;
using System.Text;
using Loadout.Apps;

namespace Loadout.Setup;

/// <summary>
/// A block of the Start-up menu tab's details panel ("Show details", P2 and P11): its heading ("ITEM", "FILE", "READ
/// ORDER", "OTHER SETTINGS"), its text (lines as written, one a line, which the panel shows read-only and selectable),
/// a muted line above the text (<see cref="Lead"/>) and under it (<see cref="Note"/>), and a line in AppWarn under it
/// (<see cref="Warning"/>); each empty when there is none.
/// </summary>
public sealed record DetailsBlock(string Heading, string Text)
{
    /// <summary>The muted line above the text: "Not saved yet", "Loadout keeps them as they are.", a launcher's name.</summary>
    public string Lead { get; init; } = string.Empty;

    /// <summary>The muted line under the text: how to change what an item starts, how a launcher's order is known.</summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>The line in AppWarn under the text: the line of a file Loadout can't read (D6).</summary>
    public string Warning { get; init; } = string.Empty;

    /// <summary>
    /// What Loadout found at each line's file, beside the text in the muted colour and outside it, so a line copied is the
    /// file's: " · found", " · missing" or empty, a line for each of the text's (ITEM); empty for none.
    /// </summary>
    public string Marks { get; init; } = string.Empty;

    /// <summary>
    /// What a screen reader names the block by: its heading, then its lead, its lines, its note and its warning, each line
    /// a sentence ("ITEM: name_OSDSYS_ITEM_1 = wLaunchELF. path1_OSDSYS_ITEM_1 = mass:/BOOT/BOOT.ELF. To make it …").
    /// </summary>
    public string AccessibleName =>
        Heading + ": " + new[] { Lead, string.Join(". ", WithMarks()), Note, Warning }
            .Where(part => part.Length > 0)
            .Aggregate(string.Empty, (said, part) => said.Length == 0 ? part : said + (said.EndsWith('.') ? " " : ". ") + part);

    // The text's lines, each with its mark.
    private IEnumerable<string> WithMarks()
    {
        var marks = Marks.Split('\n');
        return Text.Length == 0 ? [] : Text.Split('\n').Select((line, at) => at < marks.Length ? line + marks[at] : line);
    }
}

/// <summary>
/// What the Start-up menu tab's details panel shows (the design's "Details on the Start-up menu tab", with the UX
/// critique's changes): the selected item's lines as written, keys whole, " · found" or " · missing" beside a path line, apart
/// from it (<see cref="DetailsBlock.Marks"/>), where STARTS' " · missing" can tell (<see cref="MenuTargets.ShownThere"/>, display only); the menu's file as its
/// launcher names it; every place the launcher looks for its file, in its order, with what Loadout found there; and the
/// file's other lines, read-only. It is built from the read the page already has: no Bay command, nothing written, and
/// nothing in it feeds a save, a refusal or a restore.
/// </summary>
public static class MenuDetails
{
    /// <summary>The ITEM block's heading.</summary>
    public const string ItemHeading = "ITEM";

    /// <summary>The FILE block's heading.</summary>
    public const string FileHeading = "FILE";

    /// <summary>The READ ORDER block's heading.</summary>
    public const string ReadOrderHeading = "READ ORDER";

    /// <summary>The OTHER SETTINGS block's heading.</summary>
    public const string OtherHeading = "OTHER SETTINGS";

    private const string NoRow = "Select an item to see its paths.";

    private const string SeparatorLead = "A separator starts nothing.";

    private const string NotSaved = "Not saved yet";

    private const string Kept = "Loadout keeps them as they are.";

    private const string NoOther = "No other settings.";

    // How to change what an item starts without a writer of path lines (P12b dropped): add first, then remove, so the
    // refusal that keeps a way to start Loadout Bay never stands in the way.
    private const string ChangeHow = "To make it start another program: Add item… with that program, then Remove this one.";

    private const string FreeHdBootOrder = "As Free HDBoot's configurator describes it.";

    private const string Dot = " · ";

    private const string FreeHdBoot = "Free HDBoot";

    private const string FreeMcBoot = "FreeMcBoot";

    private const string OsdMenu = "OSDMenu";

    private const string HosdMenu = "HOSDMenu";

    private const string Ps2bbl = "PS2BBL";

    private static readonly string[] FreeHdBootPlaces = ["mass0:/FREEHDB.CNF", "hdd0:__sysconf/FMCB/FREEHDB.CNF", "mc0:/SYS-CONF/FREEHDB.CNF", "mc1:/SYS-CONF/FREEHDB.CNF"];

    private static readonly string[] Ps2bblPlaces =
    [
        "mc0:/BOOT/CONFIG.INI", "mc1:/BOOT/CONFIG.INI", "hdd0:__sysconf/PS2BBL/CONFIG.INI", "mass0:/PS2BBL/CONFIG.INI",
        "mc1:/SYS-CONF/PS2BBL.INI", "mc1:/PS2BBL/CONFIG.INI", "mc0:/SYS-CONF/PS2BBL.INI", "mc0:/PS2BBL/CONFIG.INI",
    ];

    /// <summary>
    /// The blocks for <paramref name="menu"/> of <paramref name="set"/> (the PS2 <paramref name="snapshot"/> read), as its
    /// <paramref name="session"/> has it with row <paramref name="row"/> selected (-1 for none), in the critique's order:
    /// ITEM (none for a menu without items), FILE, READ ORDER, and OTHER SETTINGS (none when no file of it could be read).
    /// </summary>
    public static IReadOnlyList<DetailsBlock> Of(StartupMenu menu, StartupMenuSet set, SetupSnapshot snapshot, MenuSession session, int row)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(session);
        List<DetailsBlock?> blocks =
        [
            Item(menu, session, snapshot, row),
            new DetailsBlock(FileHeading, string.Join("\n", menu.Paths.Select(LauncherForm))),
            ReadOrder(menu.Launcher, set, snapshot, menu),
            Other(menu, snapshot),
        ];
        return [.. blocks.OfType<DetailsBlock>()];
    }

    /// <summary>
    /// The blocks while <paramref name="set"/> has no menu but the PS2 shows which launcher it has (by Loadout Bay's
    /// markers: Free HDBoot's boot file, which PS2BBL's hard disk install shares, HOSDMenu's, FreeMcBoot's multi-install
    /// records, FunTuna's icon folder): a READ ORDER block for each, headed by its name, every place reading "no file" or
    /// why Loadout couldn't tell; none when no launcher is known so, or a menu is there.
    /// </summary>
    public static IReadOnlyList<DetailsBlock> WithoutMenu(StartupMenuSet set, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(snapshot);
        return set.Menus.Count > 0 ? [] : [.. KnownByMarkers(snapshot).Select(launcher => ReadOrder(launcher, set, snapshot, null) with { Lead = launcher })];
    }

    /// <summary>
    /// A file's path as its launcher names it in its own files: the PATH commands' <c>hdd0:&lt;partition&gt;/x</c> as
    /// <c>hdd0:&lt;partition&gt;:pfs:/x</c>, <c>mass0:/x</c> as <c>mass:/x</c>; a memory card's as it is.
    /// </summary>
    public static string LauncherForm(string wirePath)
    {
        ArgumentNullException.ThrowIfNull(wirePath);
        if (wirePath.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase))
        {
            var slash = wirePath.IndexOf('/', StringComparison.Ordinal);
            return slash > 5 ? wirePath[..slash] + ":pfs:" + wirePath[slash..] : wirePath;
        }

        return wirePath.StartsWith("mass0:", StringComparison.OrdinalIgnoreCase) ? "mass:" + wirePath[6..] : wirePath;
    }

    // ITEM: the selected row's lines as a save writes them, keys whole, with " · found" or " · missing" after a path.
    private static DetailsBlock? Item(StartupMenu menu, MenuSession session, SetupSnapshot snapshot, int row)
    {
        var rows = session.Rows;
        if (rows.Count == 0)
        {
            return null;
        }

        if (row < 0 || row >= rows.Count)
        {
            return new DetailsBlock(ItemHeading, string.Empty) { Lead = NoRow };
        }

        var shown = rows[row];
        // The file's lines as they are, and beside them, apart, what Loadout found at each path (U9), so a line copied is the file's.
        var lines = session.LinesAt(row);
        var marks = lines.Select(line => Found(menu, line.Key, line.Value, snapshot)).ToList();
        return new DetailsBlock(ItemHeading, string.Join("\n", lines.Select(line => Line(line.Key, line.Value))))
        {
            Marks = marks.Exists(mark => mark.Length > 0) ? string.Join("\n", marks) : string.Empty,
            Lead = shown.IsSeparator ? SeparatorLead : shown.Changed ? NotSaved : string.Empty,
            Note = session.CanEdit && !menu.IsButtons && !shown.IsSeparator ? ChangeHow : string.Empty,
        };
    }

    // " · found" or " · missing" after a line that names a file the item starts, where STARTS' " · missing" can tell.
    private static string Found(StartupMenu menu, string key, string value, SetupSnapshot snapshot)
    {
        var path = menu.IsButtons ? key.StartsWith("LK_", StringComparison.Ordinal) : key.StartsWith("path", StringComparison.Ordinal);
        return !path ? string.Empty : MenuTargets.ShownThere(value, snapshot) switch
        {
            true => Dot + "found",
            false => Dot + "missing",
            null => string.Empty,
        };
    }

    // READ ORDER: every place the launcher looks for its file, named first ("memory card 1, mc0:/…"), numbered by its order (places it reads one of, Loadout
    // can't tell which, share a number), each with what Loadout found there.
    private static DetailsBlock ReadOrder(string launcher, StartupMenuSet set, SetupSnapshot snapshot, StartupMenu? menu)
    {
        var extended = set.Menus.Any(each => each.Buttons?.Extended == true);
        var places = PlacesOf(launcher, extended);
        var ranks = places.Select(place => place.Rank).Distinct().Order().ToList();
        int Number(int rank) => ranks.IndexOf(rank) + 1;
        bool InMenu(string path) => set.Menus.Any(each => each.Paths.Contains(path, StringComparer.OrdinalIgnoreCase));
        var lines = new List<string>();
        foreach (var (path, rank) in places)
        {
            var state = State(path, set, snapshot, menu);
            if (state is null)
            {
                // A file there that no menu shows: the launcher reads one above it while that is there; with none above, it
                // is a file all the same, never "no file".
                var above = places.Where(place => place.Rank < rank && InMenu(place.Path)).Select(place => place.Rank).DefaultIfEmpty(-1).Max();
                state = above < 0 ? "a file Loadout doesn't show" : "not read while " + Number(above).ToString(CultureInfo.InvariantCulture) + " is there";
            }

            lines.Add(Number(rank).ToString(CultureInfo.InvariantCulture) + "  " + PlaceName(path) + ", " + LauncherForm(path) + Dot + state);
        }

        var note = launcher == FreeHdBoot ? FreeHdBootOrder
            : ranks.Count < places.Count ? launcher + " reads one of the places with the same number; Loadout can't tell which."
            : string.Empty;
        return new DetailsBlock(ReadOrderHeading, string.Join("\n", lines)) { Note = note };
    }

    // The place a path is on, named before it in READ ORDER (U9), so mc1 reads as memory card 2.
    private static string PlaceName(string path) =>
        path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? "memory card 1"
        : path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? "memory card 2"
        : path.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? "USB stick"
        : "hard disk";

    // What a place holds, as READ ORDER says it; null for a file there that no menu shows.
    private static string? State(string path, StartupMenuSet set, SetupSnapshot snapshot, StartupMenu? menu)
    {
        var at = menu?.Paths.ToList().FindIndex(each => Same(each, path)) ?? -1;
        if (at >= 0)
        {
            return at == 0 ? "this menu" : "this menu too: Save writes both";
        }

        if (set.Menus.FirstOrDefault(each => !ReferenceEquals(each, menu) && each.Paths.Contains(path, StringComparer.OrdinalIgnoreCase)) is { } other)
        {
            return other.UsedWhenStickIsOut ? "read while the USB stick is out" : "another menu here: " + other.ComboText;
        }

        var found = snapshot.Info.Launchers.Any(launcher => Same(launcher.ConfigPath, path));
        var file = snapshot.File(path);
        if (found && file.Error is not null)
        {
            return "Loadout Bay couldn't read it";
        }

        if (found && file.Content is not null)
        {
            return null;
        }

        // A card that isn't formatted, or isn't a PS2 card, lists as no card at all; CARD_INFO tells them apart (F31).
        return path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) && !snapshot.Card1 ? "memory card 1 " + snapshot.CardOut(0)
            : path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) && !snapshot.Card2 ? "memory card 2 " + snapshot.CardOut(1)
            : path.StartsWith("mass0:", StringComparison.OrdinalIgnoreCase) && !snapshot.Stick ? "the USB stick isn't in the PS2"
            : "no file";
    }

    // The places a launcher reads its file from, each Loadout Bay looks at when it starts (setup.c's files), with its
    // order: Free HDBoot's as LauncherConfigs.FreeHdbootRank, PS2BBL's as LauncherConfigs.Ps2bblRank (with PS2BBL
    // Extended's keys, the stick's after the cards'), FunTuna's stick before its card, and the places StartupMenus reads
    // alike (FreeMcBoot's stick and cards, OSDMenu's two cards) one rank.
    private static List<(string Path, int Rank)> PlacesOf(string launcher, bool extended) => launcher switch
    {
        FreeHdBoot => [.. FreeHdBootPlaces.Select(path => (path, LauncherConfigs.FreeHdbootRank(path)))],
        FreeMcBoot => [("mass0:/FREEMCB.CNF", 0), ("mc0:/SYS-CONF/FREEMCB.CNF", 0), ("mc1:/SYS-CONF/FREEMCB.CNF", 0)],
        StartupMenus.FunTuna => [("mass0:/FUNTUNA.CNF", 0), ("mc0:/BOOT/FUNTUNA.CNF", 1), ("mc1:/BOOT/FUNTUNA.CNF", 1)],
        OsdMenu => [("mc0:/SYS-CONF/OSDMENU.CNF", 0), ("mc1:/SYS-CONF/OSDMENU.CNF", 0)],
        HosdMenu => [("hdd0:__sysconf/osdmenu/OSDMENU.CNF", 0)],
        Ps2bbl => [.. Ps2bblPlaces
            .Select(path => (Path: path, Rank: extended && path.StartsWith("mass0:", StringComparison.Ordinal) ? 5 : LauncherConfigs.Ps2bblRank(path)!.Value))
            .OrderBy(place => place.Rank)],
        _ => [],
    };

    // OTHER SETTINGS: each readable file's lines that aren't an item's, values trimmed, then its comment count; the
    // line of a file Loadout can't read (D6) when it can name it.
    private static DetailsBlock? Other(StartupMenu menu, SetupSnapshot snapshot)
    {
        var files = menu.Paths
            .Select(path => (Path: path, Content: snapshot.File(path).Content))
            .Where(file => file.Content is not null && (menu.IsButtons || menu.Family is not null))
            .Select(file => (file.Path, Lines: menu.IsButtons ? Ps2bblFile.Parse(file.Content!).OtherLines() : MenuFile.Parse(menu.Family!.Value, file.Content!).OtherLines()))
            .ToList();
        if (files.Count == 0)
        {
            return null;
        }

        var text = new List<string>();
        foreach (var (path, lines) in files)
        {
            if (files.Count > 1)
            {
                text.Add(LauncherForm(path));
            }

            text.AddRange(lines.Lines.Count == 0 ? [NoOther] : lines.Lines.Select(line => Line(line.Key, line.Value)));
            if (lines.Comments > 0)
            {
                text.Add("And " + lines.Comments.ToString(CultureInfo.InvariantCulture) + (lines.Comments == 1 ? " comment line." : " comment lines."));
            }
        }

        var unread = files.Select(file => file.Lines.FirstUnread).FirstOrDefault(line => line is not null);
        return new DetailsBlock(OtherHeading, string.Join("\n", text))
        {
            Lead = files.Any(file => file.Lines.Lines.Count > 0) ? Kept : string.Empty,
            Warning = unread is { } line ? "Loadout can't read line " + line.Number.ToString(CultureInfo.InvariantCulture) + ": " + Visible(line.Text.Trim()) : string.Empty,
        };
    }

    // The launchers a PS2 with no menu file shows it has, by Loadout Bay's markers.
    private static IEnumerable<string> KnownByMarkers(SetupSnapshot snapshot)
    {
        var markers = snapshot.Info.Markers;
        if (markers.Any(marker => Same(marker, "hdd0:__system/osd/osdmain.elf")))
        {
            yield return FreeHdBoot;
            yield return Ps2bbl;
        }

        if (markers.Any(marker => Same(marker, "hdd0:__system/osdmenu/hosdmenu.elf")))
        {
            yield return HosdMenu;
        }

        if (markers.Any(marker => marker.EndsWith("/SYS-CONF/FMCBUINST.dat", StringComparison.OrdinalIgnoreCase) || marker.EndsWith("/SYS-CONF/uninstall.dat", StringComparison.OrdinalIgnoreCase)))
        {
            yield return FreeMcBoot;
        }

        if (markers.Any(marker => marker.EndsWith("/BXEXEC-FUNTUNA", StringComparison.OrdinalIgnoreCase)))
        {
            yield return StartupMenus.FunTuna;
        }
    }

    // A line as the panel shows it: "key = value", the value without the spaces at its end, a control byte as its picture.
    private static string Line(string key, string value) => Visible(LauncherLines.Pair(key, value.TrimEnd(' ', '\t')));

    // Control bytes (OSDSYS's BEL colour codes) as the Unicode pictures of them, which a text box shows.
    private static string Visible(string text)
    {
        if (!text.Any(char.IsControl))
        {
            return text;
        }

        var shown = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            shown.Append(c < 0x20 && c != '\t' ? (char)(0x2400 + c) : c == 0x7F ? (char)0x2421 : c);
        }

        return shown.ToString();
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The lines of a launcher's file that aren't an item's or a button entry's, up to the first line the launchers stop at
/// (<see cref="MenuFile.OtherLines"/>, <see cref="Ps2bblFile.OtherLines"/>): every <c>key = value</c> line in the
/// file's order, the count of comment lines, and the first line that keeps a file from being strict, by its number from
/// 1 and its text, when Loadout can name it (the first line the launchers stop at, one with a control byte Loadout
/// doesn't take, or a key that looks like an item's or a button's in another spelling); null when it can't, or the file
/// is strict.
/// </summary>
internal sealed record FileLines(IReadOnlyList<KeyValuePair<string, string>> Lines, int Comments, (int Number, string Text)? FirstUnread)
{
    // The lines whose key keep takes, of the lines line takes, up to the stop; first is the line FirstUnread names, or -1.
    public static FileLines Of(LauncherLines lines, Func<string, bool> keep, int first, Func<int, bool>? line = null)
    {
        var kept = new List<KeyValuePair<string, string>>();
        var comments = 0;
        for (var index = 0; index < lines.Stop; index++)
        {
            if (lines.Lines[index].Key is { } key)
            {
                if (keep(key) && (line?.Invoke(index) ?? true))
                {
                    kept.Add(KeyValuePair.Create(key, lines.Lines[index].Value));
                }
            }
            else if (lines.IsComment(index))
            {
                comments++;
            }
        }

        return new FileLines(kept, comments, first >= 0 ? (first + 1, lines.Text(first)) : null);
    }

    // The first line that keeps a file from being strict, as far as Loadout can name it: the stop, the first unclean
    // line, or the first line before the stop that breaks takes; -1 for none.
    public static int FirstOf(LauncherLines lines, Func<int, bool> breaks)
    {
        var first = Enumerable.Range(0, lines.Stop).Where(breaks).DefaultIfEmpty(-1).First();
        List<int> found = [.. new[] { first, lines.FirstUnclean, lines.Stop < lines.Lines.Count ? lines.Stop : -1 }.Where(index => index >= 0)];
        return found.Count == 0 ? -1 : found.Min();
    }
}
