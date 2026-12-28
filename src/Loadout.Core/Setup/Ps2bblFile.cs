using Loadout.Apps;

namespace Loadout.Setup;

/// <summary>
/// What a button starts in PS2BBL when it is held while the PS2 starts: its key (<c>AUTO</c> for no button,
/// <c>SELECT</c>, <c>START</c>, <c>L1</c> to <c>R3</c>, <c>UP</c>, <c>DOWN</c>, <c>LEFT</c>, <c>RIGHT</c>,
/// <c>TRIANGLE</c>, <c>CIRCLE</c>, <c>CROSS</c>, <c>SQUARE</c>), its paths in the order PS2BBL tries them (E1, E2, \u2026,
/// empty ones left out), and with PS2BBL Extended its <c>NAME_</c> (null without one) and its <c>ARG_</c> lines'
/// values, by entry and then in the file's order.
/// </summary>
public sealed record ButtonEntry(string Key, IReadOnlyList<string> Paths, string? Name, IReadOnlyList<string> Args);

/// <summary>
/// PS2BBL's settings file (<c>CONFIG.INI</c>, <c>PS2BBL.INI</c>) as its buttons: read line by line by PS2BBL's own rules,
/// and changed one button at a time, each change a new <see cref="Ps2bblFile"/>, without touching any other line: its
/// other keys (<c>SKIP_PS2LOGO</c>, <c>LOAD_IRX_E#</c>, \u2026), comments and blank lines stay byte for byte and in their place.
/// Text is Latin-1, byte for byte.
/// </summary>
/// <remarks>
/// PS2BBL (israpps/PlayStation2-Basic-BootLoader, src/main.c; Setup/SetupFixtures/SOURCES.txt in the tests cites it by
/// line) reads <c>LK_&lt;KEY&gt;_E1</c> to <c>E3</c>, comparing each key with strcmp against those it builds from
/// KEYS_ID in upper case, and a key read again replaces the first. PS2BBL Extended
/// (saildot4k/PlayStation2-Basic-BootLoader-Extended, src/loader_config.c) adds <c>NAME_&lt;KEY&gt;</c>, repeated
/// <c>ARG_&lt;KEY&gt;_E#</c> lines and entries up to E10 (CONFIG_KEY_INDEXES). So the file is <see cref="Strict"/>, the
/// only kind Loadout changes, when <see cref="LauncherLines"/> reads every line, every key that starts <c>LK_</c>,
/// <c>NAME_</c> or <c>ARG_</c> in any case is a button's in that exact spelling, its entry E1 to E3 (E1 to E10 in a file
/// with Extended's keys) with no leading zero, and no <c>LK_</c> or <c>NAME_</c> key is there twice.
/// </remarks>
public sealed class Ps2bblFile
{
    private const string LaunchPrefix = "LK_";

    private const string NamePrefix = "NAME_";

    private const string ArgPrefix = "ARG_";

    private const int Entries3 = 3;

    // PS2BBL Extended's CONFIG_KEY_INDEXES.
    private const int ExtendedEntries = 10;

    private const string Auto = "AUTO";

    // PS2BBL's buttons in the order the tab lists them (MenuSession lists its rows so).
    internal static readonly string[] Buttons =
        [Auto, "SELECT", "START", "L1", "L2", "L3", "R1", "R2", "R3", "UP", "DOWN", "LEFT", "RIGHT", "TRIANGLE", "CIRCLE", "CROSS", "SQUARE"];

    private static readonly string[] Prefixes = [LaunchPrefix, NamePrefix, ArgPrefix];

    private readonly LauncherLines _lines;

    // For each line, the button it belongs to (LK_, NAME_ or ARG_ and its entry number, 0 for NAME_), or null.
    private readonly IReadOnlyList<ButtonLine?> _owners;

    private Ps2bblFile(LauncherLines lines, bool strict, bool extended, IReadOnlyList<ButtonEntry> entries, IReadOnlyList<ButtonLine?> owners)
    {
        _lines = lines;
        Strict = strict;
        Extended = extended;
        Entries = entries;
        _owners = owners;
        var free = Buttons.Where(button => !entries.Any(entry => entry.Key == button)).ToList();
        FreeKeys = [.. free.Where(button => button == Auto)
            .Concat(LauncherConfigs.Ps2bblKeys.Where(free.Contains))
            .Concat(free.Where(button => button != Auto && !LauncherConfigs.Ps2bblKeys.Contains(button)))];
    }

    /// <summary>True when Loadout reads every line of the file by PS2BBL's rules (see the remarks): only then do the changes and <see cref="ToBytes"/> work.</summary>
    public bool Strict { get; }

    /// <summary>
    /// True when the file has PS2BBL Extended's keys (<c>NAME_&lt;KEY&gt;</c>, <c>ARG_&lt;KEY&gt;_E#</c>), which allow entries
    /// up to E10, or is a change of one that had them: the PS2's PS2BBL stays the same when its last <c>NAME_</c> line goes.
    /// </summary>
    public bool Extended { get; }

    /// <summary>The buttons that start something, in the tab's order (No button first); in a file that isn't <see cref="Strict"/>, those Loadout could read.</summary>
    public IReadOnlyList<ButtonEntry> Entries { get; }

    /// <summary>
    /// The buttons that start nothing, in the order a new entry takes them: <c>AUTO</c> first when it is free, then
    /// Loadout Bay's buttons (<c>L2</c>, <c>R2</c>, <c>L1</c>, <c>L3</c>, <c>R3</c>), then the rest in the tab's order.
    /// </summary>
    public IReadOnlyList<string> FreeKeys { get; }

    /// <summary>The file read by PS2BBL's rules. Never throws for what the bytes hold.</summary>
    public static Ps2bblFile Parse(byte[] content) => Parse(content, extended: false);

    // The file read by PS2BBL's rules, as PS2BBL Extended's when extended is true or the file has Extended's keys.
    private static Ps2bblFile Parse(byte[] content, bool extended)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lines = LauncherLines.Read(content);
        var strict = lines.Clean;
        extended |= lines.Lines.Any(line => line.Key is { } key && ButtonKey(key, ExtendedEntries) is { Prefix: NamePrefix or ArgPrefix });
        var entries = extended ? ExtendedEntries : Entries3;
        var owners = new ButtonLine?[lines.Lines.Count];
        var once = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < lines.Lines.Count; index++)
        {
            if (lines.Lines[index].Key is not { } key)
            {
                continue;
            }

            if (ButtonKey(key, entries) is { } owner)
            {
                owners[index] = owner;
                strict &= owner.Prefix == ArgPrefix || once.Add(key);
            }
            else if (key.StartsWith(LaunchPrefix, StringComparison.OrdinalIgnoreCase) || key.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                // A key that looks like a button's in another spelling, or an entry PS2BBL doesn't read.
                strict = false;
            }
        }

        var read = Enumerable.Range(0, lines.Stop).Where(index => owners[index] is not null).Select(index => (Line: lines.Lines[index], Owner: owners[index]!.Value)).ToList();
        var found = new List<ButtonEntry>();
        foreach (var button in Buttons)
        {
            var own = read.Where(part => part.Owner.Button == button).ToList();
            var paths = own.Where(part => part.Owner.Prefix == LaunchPrefix)
                .GroupBy(part => part.Owner.Entry)
                .OrderBy(entry => entry.Key)
                .Select(entry => entry.Last().Line.Value)
                .Where(path => path.Length > 0)
                .ToList();
            if (paths.Count == 0)
            {
                continue;
            }

            var name = own.Where(part => part.Owner.Prefix == NamePrefix).Select(part => part.Line.Value).LastOrDefault();
            var args = own.Where(part => part.Owner.Prefix == ArgPrefix).OrderBy(part => part.Owner.Entry).Select(part => part.Line.Value).Where(arg => arg.Length > 0);
            found.Add(new ButtonEntry(button, paths, string.IsNullOrEmpty(name) ? null : name, [.. args]));
        }

        return new Ps2bblFile(lines, strict, extended, found, owners);
    }

    /// <summary>The name the tab shows for a button: "No button" for <c>AUTO</c>, else as the PS2's pad labels it ("Select", "L2", "Triangle").</summary>
    /// <exception cref="ArgumentException">A key that isn't one of PS2BBL's buttons.</exception>
    public static string ButtonName(string key) => key switch
    {
        Auto => "No button",
        "SELECT" => "Select",
        "START" => "Start",
        "L1" or "L2" or "L3" or "R1" or "R2" or "R3" => key,
        "UP" => "Up",
        "DOWN" => "Down",
        "LEFT" => "Left",
        "RIGHT" => "Right",
        "TRIANGLE" => "Triangle",
        "CIRCLE" => "Circle",
        "CROSS" => "Cross",
        "SQUARE" => "Square",
        _ => throw new ArgumentException("That isn't one of PS2BBL's buttons.", nameof(key)),
    };

    /// <summary>
    /// <paramref name="key"/>'s lines (its <c>LK_</c>, and with PS2BBL Extended its <c>NAME_</c> and <c>ARG_</c> lines) as
    /// the file has them, in its order, up to the first line PS2BBL stops at: each key whole and its value as PS2BBL reads
    /// it, for the Start-up menu tab's details, which only show them. None for a button that starts nothing.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string>> LinesOf(string key) =>
        [.. Enumerable.Range(0, _lines.Stop).Where(line => _owners[line]?.Button == key).Select(line => KeyValuePair.Create(_lines.Lines[line].Key!, _lines.Lines[line].Value))];

    /// <summary>
    /// The file's lines that aren't a button's, up to the first line PS2BBL stops at, for the Start-up menu tab's details
    /// (P11), which only show them: every <c>key = value</c> line in the file's order (<c>OSDHISTORY_READ</c>,
    /// <c>LOAD_IRX_E#</c>, <c>SKIP_PS2LOGO</c>, <c>KEY_READ_WAIT_TIME</c> and the rest), the count of comment lines, and in
    /// a file that isn't <see cref="Strict"/> the first line that keeps it so, when Loadout can name it.
    /// </summary>
    internal FileLines OtherLines()
    {
        var first = Strict ? -1 : FileLines.FirstOf(_lines, line => _owners[line] is null && _lines.Lines[line].Key is { } key
            && Prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
        return FileLines.Of(_lines, _ => true, first, line => _owners[line] is null);
    }

    /// <summary>
    /// The file with <paramref name="key"/> starting <paramref name="paths"/>:<c>LK_&lt;KEY&gt;_E1 = \u2026</c> and on, as
    /// <c>key = value</c> in the file's line ending, as <c>LauncherConfigs.AddBayEntry</c> writes them, at the end of the
    /// file; a free button's lines that start nothing make way for them, which then go where the first of those was.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the button starts something already.</exception>
    /// <exception cref="ArgumentException">
    /// A key that isn't a button's, no path, more than PS2BBL's three (Extended's ten), or a path with a line break or
    /// another character the file can't hold.
    /// </exception>
    public Ps2bblFile Add(string key, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Free(key, nameof(key));
        if (paths.Count == 0 || paths.Count > (Extended ? ExtendedEntries : Entries3))
        {
            throw new ArgumentException("An entry starts one path or more, up to PS2BBL's own number.", nameof(paths));
        }

        var added = paths.Select((path, at) => LinePiece.New(LauncherLines.Pair(LaunchPrefix + key + "_E" + (at + 1), LauncherLines.Checked(path, nameof(paths))))).ToList();
        var pieces = new List<LinePiece>();
        for (var line = 0; line < _lines.Lines.Count; line++)
        {
            if (_owners[line]?.Button != key)
            {
                pieces.Add(LinePiece.Kept(line));
            }
            else if (added.Count > 0)
            {
                pieces.AddRange(added);
                added.Clear();
            }
        }

        pieces.AddRange(added);
        return With(pieces);
    }

    /// <summary>
    /// The file with <paramref name="from"/>'s entry under <paramref name="to"/>: every line of it (its <c>LK_</c>, and with
    /// PS2BBL Extended its <c>NAME_</c> and <c>ARG_</c> lines) stays in its place under the new button's key; the free
    /// button's lines that start nothing go.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The file isn't <see cref="Strict"/>, <paramref name="from"/> starts nothing or <paramref name="to"/> starts something.
    /// </exception>
    public Ps2bblFile ChangeButton(string from, string to)
    {
        Taken(from, nameof(from));
        Free(to, nameof(to));
        var pieces = new List<LinePiece>();
        for (var line = 0; line < _lines.Lines.Count; line++)
        {
            if (_owners[line] is not { } owner)
            {
                pieces.Add(LinePiece.Kept(line));
            }
            else if (owner.Button == from)
            {
                pieces.Add(new LinePiece(line, LauncherLines.Pair(owner.Prefix + to + (owner.Entry > 0 ? "_E" + owner.Entry : string.Empty), _lines.Lines[line].Value)));
            }
            else if (owner.Button != to)
            {
                pieces.Add(LinePiece.Kept(line));
            }
        }

        return With(pieces);
    }

    /// <summary>
    /// The file with <paramref name="key"/> starting <paramref name="paths"/>, in this order: a line whose path stays keeps
    /// every byte, a changed one its key, its spaces and its ending; a path more takes the button's next free entry, in its
    /// own empty line or in a new one right after the button's last <c>LK_</c> line, as that is written; <c>LK_</c> lines left
    /// over go. Every other line stays. Up to three paths (Extended's ten).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The file isn't <see cref="Strict"/>, the button starts nothing, or it has <c>ARG_</c> lines, which go with an entry's
    /// number, and a path would come to another entry (<see cref="HasArgs"/>).
    /// </exception>
    /// <exception cref="ArgumentException">A key that isn't a button's, no path, too many, or one the file can't hold.</exception>
    public Ps2bblFile WithPaths(string key, IReadOnlyList<string> paths)
    {
        Taken(key, nameof(key));
        var has = Entries.Single(entry => entry.Key == key).Paths;
        var values = LauncherLines.Values(paths, has, nameof(paths));
        if (values.SequenceEqual(has, StringComparer.Ordinal))
        {
            return this;
        }

        if (HasArgs(key) && (values.Count != has.Count || values.Where((value, at) => value != has[at] && has.Contains(value, StringComparer.Ordinal)).Any()))
        {
            throw new InvalidOperationException(ButtonName(key) + "'s arguments belong to its entries, so its paths stay where they are.");
        }

        return Parse(_lines.WithPaths(Slots(key), values), Extended);
    }

    /// <summary>
    /// The file with <paramref name="key"/> no longer starting <paramref name="paths"/>: its other paths move up into its
    /// first <c>LK_</c> lines and the lines left over go; with <c>ARG_</c> lines (<see cref="HasArgs"/>) its other entries stay
    /// where they are, and those that go take their <c>ARG_</c> lines along. The same file when it has none of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the button starts nothing, or would.</exception>
    /// <exception cref="ArgumentException">A key that isn't a button's.</exception>
    public Ps2bblFile WithoutPaths(string key, IReadOnlyList<string> paths)
    {
        Taken(key, nameof(key));
        if (LauncherLines.Without(Entries.Single(entry => entry.Key == key).Paths, paths) is not { } left)
        {
            return this;
        }

        if (!HasArgs(key))
        {
            return WithPaths(key, left);
        }

        var gone = Slots(key).Select((slot, at) => (slot.Line, Entry: at + 1))
            .Where(slot => slot.Line >= 0 && paths.Contains(_lines.Lines[slot.Line].Value, StringComparer.Ordinal)).Select(slot => slot.Entry).ToHashSet();
        return With([.. Enumerable.Range(0, _lines.Lines.Count)
            .Where(line => !(_owners[line] is { } owner && owner.Button == key && gone.Contains(owner.Entry))).Select(LinePiece.Kept)]);
    }

    /// <summary>True when <paramref name="key"/> has PS2BBL Extended's <c>ARG_</c> lines, each for the entry of its number.</summary>
    internal bool HasArgs(string key) => _owners.Any(owner => owner is { Prefix: ArgPrefix } own && own.Button == key);

    /// <summary>The file without <paramref name="key"/>'s entry: every line of the button goes (its <c>LK_</c>, <c>NAME_</c> and <c>ARG_</c> lines).</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, or the button starts nothing.</exception>
    public Ps2bblFile Remove(string key)
    {
        Taken(key, nameof(key));
        return With([.. Enumerable.Range(0, _lines.Lines.Count).Where(line => _owners[line]?.Button != key).Select(LinePiece.Kept)]);
    }

    /// <summary>The file's bytes: as they were read when nothing changed.</summary>
    /// <exception cref="InvalidOperationException">The file isn't <see cref="Strict"/>, so it is never written.</exception>
    public byte[] ToBytes()
    {
        CheckStrict();
        return _lines.ToBytes();
    }

    // A button's key in PS2BBL's exact spelling: LK_<KEY>_E<n> and Extended's ARG_<KEY>_E<n> with n from 1 to max, and
    // NAME_<KEY>; null for any other.
    private static ButtonLine? ButtonKey(string key, int max)
    {
        foreach (var prefix in Prefixes)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var rest = key[prefix.Length..];
            if (prefix == NamePrefix)
            {
                return Buttons.Contains(rest, StringComparer.Ordinal) ? new ButtonLine(rest, prefix, 0) : null;
            }

            var at = rest.LastIndexOf("_E", StringComparison.Ordinal);
            var entry = at > 0 ? LauncherLines.Number(rest[(at + 2)..], prefix == ArgPrefix ? ExtendedEntries : max) : 0;
            return entry > 0 && Buttons.Contains(rest[..at], StringComparer.Ordinal) ? new ButtonLine(rest[..at], prefix, entry) : null;
        }

        return null;
    }

    // The changed file, read as this one's PS2BBL reads it: Extended stays Extended when its last NAME_ or ARG_ line goes.
    private Ps2bblFile With(IReadOnlyList<LinePiece> pieces) => Parse(_lines.Join(pieces), Extended);

    private void CheckStrict()
    {
        if (!Strict)
        {
            throw new InvalidOperationException("Loadout can't read every line of PS2BBL's settings, so it changes nothing in them.");
        }
    }

    // A button's entries, E1 to E3 (Extended's E10), there or not.
    private List<PathSlot> Slots(string key) => [.. Enumerable.Range(1, Extended ? ExtendedEntries : Entries3).Select(entry => new PathSlot(
        LaunchPrefix + key + "_E" + entry,
        Enumerable.Range(0, _lines.Lines.Count).Where(line => _owners[line] == new ButtonLine(key, LaunchPrefix, entry)).DefaultIfEmpty(-1).First(),
        []))];

    private void Taken(string key, string parameter)
    {
        Button(key, parameter);
        if (!Entries.Any(entry => entry.Key == key))
        {
            throw new InvalidOperationException(ButtonName(key) + " starts nothing.");
        }
    }

    private void Free(string key, string parameter)
    {
        Button(key, parameter);
        if (Entries.Any(entry => entry.Key == key))
        {
            throw new InvalidOperationException(ButtonName(key) + " starts something already.");
        }
    }

    private void Button(string key, string parameter)
    {
        ArgumentNullException.ThrowIfNull(key, parameter);
        CheckStrict();
        if (!Buttons.Contains(key, StringComparer.Ordinal))
        {
            throw new ArgumentException("That isn't one of PS2BBL's buttons.", parameter);
        }
    }

    // A line of a button: the button, its key's prefix (LK_, NAME_, ARG_) and its entry (0 for NAME_).
    private readonly record struct ButtonLine(string Button, string Prefix, int Entry);
}
