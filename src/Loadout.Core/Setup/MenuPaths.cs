using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>
/// A row of the paths dialog as typed: its device, the hard disk's partition (empty on another device) and the file's
/// folders and name after the fixed '/' (<c>APPS/MYAPP.ELF</c>).
/// </summary>
public sealed record PathRow(PathDevice Device, string Partition, string Path);

/// <summary>What the paths dialog's check found for a row.</summary>
public enum PathState
{
    /// <summary>Not checked since the row last changed.</summary>
    Unchecked,

    /// <summary>The file is there as the launcher names it.</summary>
    Found,

    /// <summary>The file, its folder or its partition isn't there.</summary>
    NotFound,

    /// <summary>The device is out of the PS2, or Loadout Bay couldn't list the folder: the file may be there.</summary>
    CantCheck,

    /// <summary>The file is there in other capitals on a device that tells them apart, where the launcher wouldn't find it.</summary>
    FoundAs,
}

/// <summary>
/// A row's check: its state, the sentence the note under the rows says for it (empty for <see cref="PathState.Found"/>),
/// and the name as the device holds it where it was found in other capitals (<see cref="PathState.FoundAs"/>, or
/// <see cref="PathState.CantCheck"/> for either memory card with the other one out).
/// </summary>
public sealed record PathCheck(PathState State, string Sentence, string FoundName = "")
{
    /// <summary>The row's state as the dialog shows it beside the path: "Found", "Not found", "Can't check", "Found as myapp.elf".</summary>
    public string Text => State switch
    {
        PathState.Found => "Found",
        PathState.NotFound => "Not found",
        PathState.CantCheck => "Can't check",
        PathState.FoundAs => "Found as " + FoundName,
        _ => string.Empty,
    };

    /// <summary>The link that puts the name found in the box and checks again: "Use myapp.elf"; null when no name was found in other capitals.</summary>
    public string? Use => FoundName.Length > 0 ? "Use " + FoundName : null;

    /// <summary>True for a hard disk without the partition typed (its sentence says so, as the deepest place there).</summary>
    public bool NoPartition { get; init; }
}

/// <summary>Why the paths dialog's check couldn't run: Loadout Bay couldn't be reached, or it serves another page.</summary>
public enum PathsTrouble
{
    None,
    Unreachable,
    Silent,
    Installing,
    Reading,
    AppsBusy,
}

/// <summary>
/// What the paths dialog shows: the "In FREEHDB.CNF:" line (empty with no value yet), the note under the rows (muted, or
/// in AppWarn), Confirm's label and whether it is on, whether the item goes in at once (every row found), and whether
/// Confirm adds it as the rows were checked, without a new check (a row found, with "_Add"; or "_Add anyway").
/// </summary>
public sealed record PathsView(string Values, string Note, bool NoteIsWarning, string ConfirmLabel, bool CanConfirm, bool AddsNow, bool AddsAsChecked = false);

/// <summary>
/// The rules of the paths dialog, which Add item…'s "Another program on the PS2…" and PS2BBL Add…'s open: up to three
/// paths, each a device the launcher and Loadout Bay's guard both read (<see cref="Devices"/>), a partition for the hard
/// disk, and the file's folders and name in the characters Loadout Bay's folder lists carry, the file's name ending in
/// .elf; each value checked on the PS2 before the item is made (<see cref="CheckAsync"/>), and what the dialog then says
/// and offers (<see cref="View"/>). It writes nothing: the values it gives go through <see cref="MenuSession"/>'s Add or
/// AddButton, which judge them again (<see cref="LauncherValue"/>).
/// </summary>
/// <remarks>
/// The check lists each file's folder through Loadout Bay: a memory card and the hard disk tell capitals apart, so there
/// the name must match in its case (in another case it is "Found as", which the launcher wouldn't find); the USB stick
/// takes any case, as <see cref="MenuTargets"/>' listings do. A device that is out can't be checked: its row counts as
/// neither found nor missing. Every row found adds the item at once; one found keeps "Add", which adds it as checked, with
/// what the other rows found as a plain note; none found with one that couldn't be checked offers "Add anyway"; none
/// found where every row was checked is refused, as FreeMcBoot's family hides such an item, with what the check saw at
/// each row's deepest folder there, and a row found in other capitals points to its "Use myapp.elf".
/// </remarks>
public sealed class MenuPaths
{
    /// <summary>The rows the dialog shows: FreeMcBoot's family takes three paths an item, PS2BBL at least three a button.</summary>
    public const int RowCount = 3;

    /// <summary>The muted line under the rows (PA10).</summary>
    public const string Hint = "For example APPS/WLE/WLE.ELF. Names hold letters, digits, spaces and _ . - + ( ); / goes between folders; the file's name ends in .elf.";

    private const string Checking = "Checking on the PS2…";

    private static readonly PathDevice[] Offered = [PathDevice.MemoryCard1, PathDevice.MemoryCard2, PathDevice.EitherCard, PathDevice.UsbStick, PathDevice.HardDisk];

    private readonly StartupMenu _menu;
    private readonly SetupSnapshot _snapshot;
    private readonly string? _button;
    private readonly string? _partition;

    /// <param name="menu">The menu the item goes into.</param>
    /// <param name="snapshot">The read the page shows.</param>
    /// <param name="button">For PS2BBL, the button's name ("R1"); null for a menu.</param>
    /// <param name="partition">The partition a program picked on the Files tab is in, which the box then lists too; null for none.</param>
    public MenuPaths(StartupMenu menu, SetupSnapshot snapshot, string? button = null, string? partition = null)
    {
        _partition = partition;
        _menu = menu ?? throw new ArgumentNullException(nameof(menu));
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _button = button;
        var hardDisk = _menu.Launcher != StartupMenus.FunTuna && StartupMenus.StartsFromHardDisk(_menu);
        Devices = [.. Offered.Where(device => device != PathDevice.HardDisk || hardDisk)];
        DevicesNote = hardDisk ? string.Empty
            : _menu.Launcher == StartupMenus.FunTuna ? "FunTuna has no hard disk support, so the hard disk isn't offered."
            : _menu.Launcher + " " + MenuTexts.Places(_menu.Paths, "or") + " starts nothing from the hard disk, so the hard disk isn't offered.";
    }

    /// <summary>The body under the title: "Free HDBoot tries these in order and starts the first one it finds. Type each file's folders and name as they are on the PS2."</summary>
    public string Body => Launcher + " tries these in order and starts the first one it finds. Type each file's folders and name as they are on the PS2.";

    /// <summary>The devices each row offers, in this order: memory card 1, memory card 2, either, the USB stick, and the hard disk where the launcher starts from it (rows 2 and 3 add None).</summary>
    public IReadOnlyList<PathDevice> Devices { get; }

    /// <summary>
    /// Why the hard disk isn't offered (PA8): "FreeMcBoot on memory card 1 starts nothing from the hard disk, so the hard
    /// disk isn't offered.", "FunTuna has no hard disk support, so the hard disk isn't offered."; empty when it is.
    /// </summary>
    public string DevicesNote { get; }

    /// <summary>
    /// The partitions the partition box lists: OPL's first, then the ones the launchers' files name or are in, then
    /// <c>__common</c>, <c>__sysconf</c> and <c>__system</c>, each once, never a game's (<c>PP.</c>).
    /// </summary>
    public IReadOnlyList<string> Partitions
    {
        get
        {
            var named = _snapshot.Info.LaunchPaths.Concat(_snapshot.Files.Keys).Concat(_snapshot.Info.LaunchBy.Select(pair => pair.TargetPath))
                .Select(Partition).OfType<string>();
            return [.. new[] { _snapshot.Info.OplPartition }.Concat(named).Concat([_partition ?? string.Empty, "__common", "__sysconf", "__system"])
                .Where(name => name.Length > 0 && !IsGames(name) && name.Length <= LauncherValue.PartitionMax && BayWire.IsPathName(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)];

            static string? Partition(string path) =>
                path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase) && path.IndexOf('/', StringComparison.Ordinal) is var slash and > 5 ? path[5..slash] : null;
        }
    }

    // The launcher as the sentences name it.
    private string Launcher => _menu.IsButtons ? "PS2BBL" : _menu.Launcher;

    // The read's own sign that the PS2 has a hard disk: it starts from it, OPL's partition, a launcher's file, a marker, a
    // file read or a folder listed there, or an app in OPL's APPS on it. Without one, a partition that doesn't list may
    // be a hard disk that's out.
    private bool HardDiskSeen =>
        _snapshot.Info.HardDiskBoot == true
        || _snapshot.HasOplPartition
        || _snapshot.Info.Launchers.Any(launcher => OnHardDisk(launcher.ConfigPath))
        || _snapshot.Info.Markers.Any(OnHardDisk)
        || _snapshot.Files.Values.Any(file => file.Content is not null && OnHardDisk(file.Path))
        || _snapshot.Listings.Any(listing => listing.Value is not null && OnHardDisk(listing.Key))
        || _snapshot.Apps.Any(app => OnHardDisk(app.Path));

    // FreeMcBoot's family hides an item none of whose files is there.
    private bool Hides => _menu.Launcher is "FreeMcBoot" or "Free HDBoot" or StartupMenus.FunTuna;

    /// <summary>The partition box's tooltip and name for screen readers.</summary>
    public const string PartitionName = "Partition on the hard disk";

    /// <summary>
    /// True when the partition box only offers <see cref="Partitions"/> to pick from: the read saw the hard disk, so its
    /// partitions are known (OPL's, those its launchers' files name, and the PS2's own); false where it saw no sign of a
    /// hard disk, when a partition can be typed.
    /// </summary>
    public bool PartitionsListed => HardDiskSeen;

    /// <summary>A row as a screen reader names it: "Path 1: mc0:/APPS/WLE.ELF", "Path 2: USB stick, no path yet", "Path 3: None".</summary>
    public static string Named(PathRow row, int index)
    {
        ArgumentNullException.ThrowIfNull(row);
        var label = "Path " + (index + 1) + ": ";
        return row.Device == PathDevice.None ? label + DeviceText(PathDevice.None)
            : row.Path.Length == 0 ? label + DeviceText(row.Device) + ", no path yet"
            : label + Value(row);
    }
    /// <summary>A device as the rows' boxes name it: "Memory card 1", "Memory card 2", "Either memory card", "USB stick", "Hard disk", "None".</summary>
    public static string DeviceText(PathDevice device) => device switch
    {
        PathDevice.MemoryCard1 => "Memory card 1",
        PathDevice.MemoryCard2 => "Memory card 2",
        PathDevice.EitherCard => "Either memory card",
        PathDevice.UsbStick => "USB stick",
        PathDevice.HardDisk => "Hard disk",
        _ => "None",
    };

    /// <summary>A character the path box takes, as typed or pasted: letters, digits, space, <c>_ . - + ( )</c> and '/'.</summary>
    public static bool IsPathChar(char c) => c == '/' || IsPartitionChar(c);

    /// <summary>A character the partition box takes: letters, digits, space and <c>_ . - + ( )</c>.</summary>
    public static bool IsPartitionChar(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or '-' or '+' or '(' or ')';

    /// <summary>The path with its file's name replaced by <paramref name="found"/>, as "Use myapp.elf" puts it in the box.</summary>
    public static string UseName(string path, string found)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(found);
        var slash = path.LastIndexOf('/');
        return path[..(slash + 1)] + found;
    }

    /// <summary>The dialog's title: "Add "My app" to Free HDBoot's menu"; PS2BBL's "Let PS2BBL start another program on R1".</summary>
    public string Title(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _menu.IsButtons ? "Let PS2BBL start another program on " + _button : "Add \"" + name + "\" to " + _menu.Title;
    }

    /// <summary>
    /// What a paste into a path box does: a whole value of a form the rows offer (<c>mc0:/…</c>, <c>mc1:/…</c>,
    /// <c>mc?:/…</c>, <c>mass:/…</c>, <c>hdd0:&lt;partition&gt;:pfs:/…</c>, the hard disk only where it is offered; spaces
    /// and line ends around it aside) fills the row (Row); a path of the box's characters is pasted as it is (line ends
    /// around it aside), its first '/' left out, as the box has one before it (Text); anything else is refused (both null),
    /// a hard disk's value too whose partition the box doesn't list while it is a list (<see cref="PartitionsListed"/>).
    /// </summary>
    public (PathRow? Row, string? Text) Paste(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim(' ', '\t', '\r', '\n');
        if (LauncherValue.Split(trimmed) is { } whole)
        {
            // A partition the box doesn't list can't be picked, so it can't be pasted either (PartitionsListed).
            var partitionTaken = whole.Device != PathDevice.HardDisk || !PartitionsListed || Partitions.Contains(whole.Partition, StringComparer.Ordinal);
            return Devices.Contains(whole.Device) && !IsGames(whole.Partition) && partitionTaken ? (new PathRow(whole.Device, whole.Partition, whole.Inner), null) : (null, null);
        }

        var path = text.Trim('\t', '\r', '\n');
        return path.Length > 0 && path.All(IsPathChar) ? (null, path.TrimStart('/')) : (null, null);
    }

    /// <summary>The tooltip and help text of a path box on None, which takes no typing, only a whole value pasted.</summary>
    public const string NoDeviceHelp = "Choose a device first, or paste a whole path such as mc0:/APPS/WLE.ELF.";

    /// <summary>
    /// Why a paste into a path box on <paramref name="device"/> is refused, for the dialog's note, where the user can do
    /// something about it: a hard disk's value whose partition the box doesn't list while it is a list ("Loadout didn't
    /// paste it: the partition __foo isn't in the list. Choose a partition from the list, then type the path."), or a path
    /// into a row on None (<see cref="NoDeviceHelp"/>); null for a paste taken, and for one that is no path at all.
    /// </summary>
    public string? PasteRefusal(string text, PathDevice device)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (row, path) = Paste(text);
        if (row is not null)
        {
            return null;
        }

        if (LauncherValue.Split(text.Trim(' ', '\t', '\r', '\n')) is { Device: PathDevice.HardDisk } whole && Devices.Contains(PathDevice.HardDisk)
            && PartitionsListed && !Partitions.Contains(whole.Partition, StringComparer.Ordinal))
        {
            return "Loadout didn't paste it: the partition " + whole.Partition + " isn't in the list. Choose a partition from the list, then type the path.";
        }

        return path is not null && device == PathDevice.None ? NoDeviceHelp : null;
    }

    /// <summary>True when row <paramref name="index"/> can be filled: the first always, another while the one above it has a device and a path.</summary>
    public static bool IsOn(IReadOnlyList<PathRow> rows, int index)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return index == 0 || (index < rows.Count && IsOn(rows, index - 1) && rows[index - 1].Device != PathDevice.None && rows[index - 1].Path.Length > 0);
    }

    /// <summary>How many characters the path box of <paramref name="row"/> takes: what a launcher's 255 leave after its device, partition and '/'.</summary>
    public static int PathRoom(PathRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Math.Max(0, LauncherValue.MaxLength - Prefix(row).Length - 1);
    }

    /// <summary>The values the rows in use hold, as a launcher's line will (<c>mc0:/APPS/MYAPP.ELF</c>), each with a path typed.</summary>
    public static IReadOnlyList<string> Values(IReadOnlyList<PathRow> rows) => [.. Used(rows).Where(row => row.Path.Length > 0).Select(Value)];

    /// <summary>
    /// What the dialog shows for <paramref name="rows"/>, checked as <paramref name="checks"/> says (one a row in use; null
    /// while unchecked since the last edit), while <paramref name="checking"/>, or after a check that couldn't run
    /// (<paramref name="trouble"/>).
    /// </summary>
    public PathsView View(IReadOnlyList<PathRow> rows, IReadOnlyList<PathCheck>? checks, bool checking = false, PathsTrouble trouble = PathsTrouble.None)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var values = Values(rows);
        var line = values.Count == 0 ? string.Empty : "In " + LauncherConfigs.FileName(_menu.Paths[0]) + ": " + string.Join(", ", values);
        PathsView Shown(string note, bool warning, string label, bool can, bool adds = false) => new(line, note, warning, label, can, adds);

        if (checking)
        {
            return Shown(Checking, false, "_Add", false);
        }

        var (ready, problem) = Ready(rows);
        if (!ready)
        {
            return Shown(problem, false, "_Add", false);
        }

        if (trouble != PathsTrouble.None)
        {
            return Shown(TroubleText(trouble), true, "_Add", true);
        }

        if (checks is null || checks.Count == 0)
        {
            return Shown(string.Empty, false, "_Add", true);
        }

        if (checks.All(check => check.State == PathState.Found))
        {
            return Shown(string.Empty, false, "_Add", true, adds: true);
        }

        var found = checks.Any(check => check.State == PathState.Found);
        var cant = checks.Any(check => check.State == PathState.CantCheck);
        var said = checks.Where(check => check.State != PathState.Found && check.Sentence.Length > 0).Select(check => check.Sentence).Distinct(StringComparer.Ordinal).ToList();
        var one = checks.Count == 1;
        if (found)
        {
            // The launcher finds a file now: Add adds it as checked, and what the other rows found is a plain note.
            return Shown(Join([.. said, Launcher + " skips a path it doesn't find and tries the next."]), false, "_Add", true) with { AddsAsChecked = true };
        }

        if (cant)
        {
            return Shown(Join([.. said, OnlyWhenFound()]), false, "_Add anyway", true) with { AddsAsChecked = true };
        }

        // Every row was checked and none found: the launcher wouldn't start the item. Each row says what the check saw
        // there; a row found in other capitals points to its Use link, never to the none-found words, which would deny it;
        // a device that is out is Can't check, never here, so the refusal doesn't ask to put one in.
        var uses = checks.Where(check => check.State == PathState.FoundAs && check.Use is not null).Select(check => check.Use!).ToList();
        var refusal = uses.Count > 0
            ? "Choose " + string.Join(" or ", uses) + ", or check the " + (one ? "path" : "paths") + "."
            : "Loadout doesn't find " + (one ? "this file" : "any of these files") + " on the PS2, and " + NoneStarts()
                + " Check the " + (one ? "path" : "paths") + " and choose Add again.";
        return Shown(Join([.. said, refusal]), true, "_Add", true);
    }

    /// <summary>
    /// Checks each row in use on the PS2 through <paramref name="bay"/>: lists the file's folder (both cards' for either
    /// memory card), and where it isn't there, the device's root or the hard disk's partition, to tell a device that is out
    /// from a folder that isn't there.
    /// </summary>
    /// <exception cref="LoadoutBayException">The connection was lost (a failure Loadout Bay didn't answer with a status).</exception>
    public async Task<IReadOnlyList<PathCheck>> CheckAsync(LoadoutBayClient bay, IReadOnlyList<PathRow> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(rows);
        var checks = new List<PathCheck>();
        foreach (var row in Used(rows))
        {
            checks.Add(await CheckAsync(bay, row, cancellationToken).ConfigureAwait(false));
        }

        return checks;
    }

    private async Task<PathCheck> CheckAsync(LoadoutBayClient bay, PathRow row, CancellationToken cancellationToken)
    {
        var parts = row.Path.Split('/');
        var name = parts[^1];
        var folders = parts[..^1];
        if (row.Device == PathDevice.HardDisk)
        {
            var root = "hdd0:" + row.Partition;
            var found = await FindAsync(bay, root, folders, name, exactCase: true, cancellationToken).ConfigureAwait(false);
            if (found.Missing && found.Seen is null && await ListedAsync(bay, root, cancellationToken).ConfigureAwait(false) is not true)
            {
                return HardDiskSeen
                    ? new PathCheck(PathState.NotFound, "The hard disk has no partition " + row.Partition + ".") { NoPartition = true }
                    : new PathCheck(PathState.CantCheck, CouldntCheck(name, "the hard disk isn't in the PS2"));
            }

            return Judged(found, name, "the hard disk", "The hard disk", ("The hard disk's partition " + row.Partition, "in the hard disk's partition " + row.Partition));
        }

        if (row.Device == PathDevice.UsbStick)
        {
            return Judged(await FindOnAsync(bay, "mass0:/", folders, name, exactCase: false, cancellationToken).ConfigureAwait(false), name, "the USB stick", string.Empty, ("The USB stick", "on the USB stick"));
        }

        var cards = row.Device switch
        {
            PathDevice.MemoryCard1 => new[] { 0 },
            PathDevice.MemoryCard2 => [1],
            _ => [0, 1],
        };
        var each = new List<(int Card, Found Found)>();
        foreach (var card in cards)
        {
            each.Add((card, await FindOnAsync(bay, "mc" + card + ":/", folders, name, exactCase: true, cancellationToken).ConfigureAwait(false)));
        }

        if (each.Any(one => one.Found.Exact))
        {
            return new PathCheck(PathState.Found, string.Empty);
        }

        // A card that couldn't be checked leaves the row unchecked, though the other holds the name in other capitals: the
        // launcher may find the file on the card that's out.
        var other = each.Select(one => one.Found.Other).FirstOrDefault(held => held is not null) ?? string.Empty;
        var capitals = other.Length > 0 ? "A memory card tells capitals apart, so " + Launcher + " wouldn't find " + name + "." : string.Empty;
        var outs = each.Where(one => one.Found.Out).Select(one => one.Card).ToList();
        // A card that isn't formatted is out too, as Loadout Bay finds no formatted card there.
        var unchecked_ = outs.Count == 2 ? CouldntCheck(name, "no formatted memory card is in the PS2")
            : outs.Count == 1 ? CouldntCheck(name, "memory card " + (outs[0] + 1) + " isn't in the PS2, or isn't formatted")
            : each.Any(one => one.Found.Failed) ? CouldntCheck(name, "Loadout Bay couldn't read its folder")
            : null;
        if (unchecked_ is not null)
        {
            return new PathCheck(PathState.CantCheck, Join([capitals, unchecked_]), other);
        }

        if (other.Length > 0)
        {
            return new PathCheck(PathState.FoundAs, capitals, other);
        }

        // Not on any card checked: what each card's check saw at the deepest folder there.
        var seen = each.Select(one => one.Found.Seen is { } sight ? Sighting(sight, ("Memory card " + (one.Card + 1), "on memory card " + (one.Card + 1))) : null).OfType<string>().ToList();
        return new PathCheck(
            PathState.NotFound,
            seen.Count == each.Count ? Join(seen) : name + " isn't on " + (cards.Length == 2 ? "either memory card" : "memory card " + (cards[0] + 1)) + " now.");
    }

    // A row's check from what its folder's listing found, on one device; a file not found says what the check saw at the
    // deepest folder there (where: the device as a sentence's subject, and after a folder's name).
    private PathCheck Judged(Found found, string name, string place, string capitals, (string Subject, string On) where) =>
        found.Exact ? new PathCheck(PathState.Found, string.Empty)
        : found.Other is { } other ? new PathCheck(PathState.FoundAs, capitals + " tells capitals apart, so " + Launcher + " wouldn't find " + name + ".", other)
        : found.Out ? new PathCheck(PathState.CantCheck, CouldntCheck(name, place + " isn't in the PS2"))
        : found.Failed ? new PathCheck(PathState.CantCheck, CouldntCheck(name, "Loadout Bay couldn't read its folder"))
        : new PathCheck(PathState.NotFound, found.Seen is { } seen ? Sighting(seen, where) : name + " isn't on " + place + " now.");

    // What the check saw at the deepest folder there, for a row not found: "Memory card 1 has no folder APPS.", "APPS on
    // memory card 1 has no folder WLE, only wle.", "APPS on memory card 1 holds WLE.ELF and OPNPS2LD.ELF." (its files,
    // the programs first, three at most and "and 4 more"), "APPS on memory card 1 holds no files, only the folders WLE and
    // OPL." (its folders when it holds no file, three at most and "and 2 more"), "EMPTY on memory card 1 holds no files.".
    private static string Sighting(Seen seen, (string Subject, string On) where)
    {
        var folder = seen.Folder.Length == 0 ? where.Subject : string.Join("/", seen.Folder) + " " + where.On;
        if (seen.NoFolder is { } missing)
        {
            return folder + " has no folder " + missing + (seen.OtherCase is { } other ? ", only " + other : string.Empty) + ".";
        }

        if (seen.Files.Count == 0)
        {
            return folder + " holds no files" + (seen.Folders.Count switch
            {
                0 => string.Empty,
                1 => ", only the folder " + seen.Folders[0],
                _ => ", only the folders " + Listed(seen.Folders),
            }) + ".";
        }

        return folder + " holds " + Listed([.. seen.Files.OrderBy(file => file.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) ? 0 : 1)]) + ".";

        // "A", "A and B", "A, B and C", "A, B, C and 2 more".
        static string Listed(IReadOnlyList<string> names) => names.Count switch
        {
            1 => names[0],
            2 or 3 => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
            _ => string.Join(", ", names.Take(3)) + " and " + (names.Count - 3) + " more",
        };
    }

    // A file on a card or the stick: its folder's listing, and when that folder isn't there and no folder above it told,
    // the device's root, which tells a device that's out (-ENODEV) from a folder that isn't there.
    private static async Task<Found> FindOnAsync(LoadoutBayClient bay, string root, string[] folders, string name, bool exactCase, CancellationToken cancellationToken)
    {
        var found = await FindAsync(bay, root, folders, name, exactCase, cancellationToken).ConfigureAwait(false);
        return found.Missing && found.Seen is null && folders.Length > 0 && await ListedAsync(bay, root, cancellationToken).ConfigureAwait(false) is null
            ? found with { Out = true }
            : found;
    }

    // What the listing of a file's folder holds: the name in its case, in another case (on a device that tells them
    // apart), nothing (Missing, with the folder's files seen), or no listing: the device out (-ENODEV) or another
    // failure. A folder that isn't there is looked for upwards (AboveAsync).
    private static async Task<Found> FindAsync(LoadoutBayClient bay, string root, string[] folders, string name, bool exactCase, CancellationToken cancellationToken)
    {
        var (entries, status) = await ListAsync(bay, Folder(root, folders), cancellationToken).ConfigureAwait(false);
        if (entries is null)
        {
            return status switch
            {
                BayWire.StatusNotFound => await AboveAsync(bay, root, folders, exactCase, cancellationToken).ConfigureAwait(false),

                // A card or the stick that's out; on the hard disk, its partition tells (the caller lists it).
                BayWire.StatusNoDevice => root.StartsWith("hdd0:", StringComparison.Ordinal) ? new Found(Missing: true) : new Found(Out: true),
                _ => new Found(Failed: true),
            };
        }

        var files = entries.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToList();
        if (files.Exists(file => string.Equals(file, name, exactCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
        {
            return new Found(Exact: true);
        }

        return files.Find(file => string.Equals(file, name, StringComparison.OrdinalIgnoreCase)) is { } other
            ? new Found(Other: other)
            : new Found(Missing: true, Seen: new Seen(folders, null, null, files, [.. entries.Where(entry => entry.IsFolder).Select(entry => entry.Name)]));
    }

    // The deepest folder above a file's folder that lists, and the folder it lacks (with one of that name in other
    // capitals on a device that tells them apart); Missing with nothing seen when none lists or Loadout Bay answers
    // otherwise (the caller lists the device's root or partition to tell why), Out for a card or the stick that is out.
    private static async Task<Found> AboveAsync(LoadoutBayClient bay, string root, string[] folders, bool exactCase, CancellationToken cancellationToken)
    {
        for (var depth = folders.Length - 1; depth >= 0; depth--)
        {
            var (entries, status) = await ListAsync(bay, Folder(root, folders[..depth]), cancellationToken).ConfigureAwait(false);
            if (entries is not null)
            {
                var missing = folders[depth];
                var other = exactCase
                    ? entries.Where(entry => entry.IsFolder && !string.Equals(entry.Name, missing, StringComparison.Ordinal) && string.Equals(entry.Name, missing, StringComparison.OrdinalIgnoreCase))
                        .Select(entry => entry.Name).FirstOrDefault()
                    : null;
                return new Found(Missing: true, Seen: new Seen(folders[..depth], missing, other, [], []));
            }

            if (status == BayWire.StatusNoDevice && !root.StartsWith("hdd0:", StringComparison.Ordinal))
            {
                return new Found(Out: true);
            }

            if (status != BayWire.StatusNotFound)
            {
                break;
            }
        }

        return new Found(Missing: true);
    }

    // A folder's listing, or null with Loadout Bay's status for it.
    private static async Task<(IReadOnlyList<BayPathEntry>? Entries, int Status)> ListAsync(LoadoutBayClient bay, string folder, CancellationToken cancellationToken)
    {
        try
        {
            return (await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false), 0);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return (null, ex.Status);
        }
    }

    // A folder on a device: its root (mc0:/, mass0:/, hdd0:+OPL) with these folders under it.
    private static string Folder(string root, string[] folders) =>
        folders.Length == 0 ? root : (root.EndsWith('/') ? root : root + "/") + string.Join("/", folders);

    // Whether a device's root or a partition lists: true, false (not there), or null for a device that's out.
    private static async Task<bool?> ListedAsync(LoadoutBayClient bay, string root, CancellationToken cancellationToken)
    {
        try
        {
            _ = await bay.ListPathAsync(root, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice)
        {
            return null;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return false;
        }
    }

    // The rows in use: the first, and each one on with a device.
    private static IEnumerable<PathRow> Used(IReadOnlyList<PathRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where((row, at) => at < RowCount && IsOn(rows, at) && row.Device != PathDevice.None);
    }

    // Whether the rows in use make values Add can take, and else the first thing to fix (empty while one is only not
    // finished: path 1 or a partition not typed yet, a file's name not ending in .elf yet; path 2 or 3 given a device and
    // no path says to type one or choose None).
    private static (bool Ready, string Problem) Ready(IReadOnlyList<PathRow> rows)
    {
        var used = Used(rows).ToList();
        for (var at = 0; at < used.Count; at++)
        {
            var (row, path) = (used[at], "Path " + (at + 1));
            if (at > 0 && row.Path.Length == 0)
            {
                return (false, path + ": type a path or choose None.");
            }

            if (row.Device == PathDevice.HardDisk)
            {
                if (row.Partition.Length == 0)
                {
                    return (false, string.Empty);
                }

                if (IsGames(row.Partition))
                {
                    return (false, path + ": a partition whose name starts with PP. holds a game, not a program.");
                }

                if (row.Partition[^1] is '.' or ' ')
                {
                    return (false, path + ": a name can't end in . or a space.");
                }

                if (row.Partition.Length > LauncherValue.PartitionMax)
                {
                    return (false, path + ": a partition's name holds " + LauncherValue.PartitionMax + " characters at most.");
                }
            }

            var names = row.Path.Split('/');
            var file = names[^1];
            for (var name = 0; name < names.Length - 1; name++)
            {
                if (names[name].Length == 0)
                {
                    return (false, path + ": a name goes between each two /.");
                }

                if (names[name][^1] is '.' or ' ')
                {
                    return (false, path + ": a name can't end in . or a space.");
                }
            }

            if (names.Any(name => name.Length > LauncherValue.NameMax))
            {
                return (false, path + ": a name holds " + LauncherValue.NameMax + " characters at most.");
            }

            if (Value(row).Length > LauncherValue.MaxLength)
            {
                return (false, path + " is too long: a launcher reads " + LauncherValue.MaxLength + " characters at most.");
            }

            if (!file.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) || file.Length == ".elf".Length || !BayWire.IsPathName(file))
            {
                return (false, string.Empty);
            }

            var same = used.FindIndex(other => string.Equals(Value(other), Value(row), StringComparison.OrdinalIgnoreCase));
            if (same < at)
            {
                return (false, path + " is the same as path " + (same + 1) + ".");
            }
        }

        return (used.Count > 0, string.Empty);
    }

    // A row's value as a launcher's line will hold it, as typed.
    private static string Value(PathRow row) => Prefix(row) + "/" + row.Path;

    private static string Prefix(PathRow row) => row.Device switch
    {
        PathDevice.MemoryCard1 => "mc0:",
        PathDevice.MemoryCard2 => "mc1:",
        PathDevice.EitherCard => "mc?:",
        PathDevice.UsbStick => "mass:",
        PathDevice.HardDisk => "hdd0:" + row.Partition + ":pfs:",
        _ => string.Empty,
    };

    private static bool OnHardDisk(string path) => path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase);

    // A game's partition, which never holds a program Loadout offers to start.
    private static bool IsGames(string partition) => partition.StartsWith("PP.", StringComparison.OrdinalIgnoreCase);

    private static string CouldntCheck(string name, string why) => "Loadout couldn't check " + name + ": " + why + ".";

    private static string Join(IEnumerable<string> sentences) => string.Join(" ", sentences.Where(sentence => sentence.Length > 0));

    // What the launcher does with an item none of whose files is there, in PA3.
    private string NoneStarts() =>
        _menu.IsButtons ? "PS2BBL can't start " + _button + "'s program while none of its files is there."
        : Hides ? Launcher + " hides an item none of whose files is there."
        : Launcher + " can't start an item none of whose files is there.";

    // The tail of Add anyway's note when no row was found and one couldn't be checked.
    private string OnlyWhenFound() =>
        _menu.IsButtons ? "PS2BBL starts " + _button + "'s program only when it finds one of its files."
        : Hides ? Launcher + " shows the item only when it finds one of its files."
        : Launcher + " starts the item only when it finds one of its files.";

    private static string TroubleText(PathsTrouble trouble) => trouble switch
    {
        PathsTrouble.Silent => Loadout.Bay.BaySearch.OnButSilent,
        PathsTrouble.Installing => "Loadout Bay is installing a game. Try again when it's done.",
        PathsTrouble.Reading => SetupTexts.Busy.Headline + ". " + SetupTexts.Busy.Detail,
        PathsTrouble.AppsBusy => SetupTexts.AppsBusy.Headline + ". " + SetupTexts.AppsBusy.Detail,
        _ => "Couldn't reach Loadout Bay, so Loadout couldn't check the files.",
    };

    // What a folder's listing found for a file.
    private sealed record Found(bool Exact = false, string? Other = null, bool Missing = false, bool Out = false, bool Failed = false, Seen? Seen = null);

    // What the check saw at the deepest folder there of a file not found: that folder (none for the device's root), the
    // folder it lacks (null when the file's own folder is there) with one of its name in other capitals, and its files and
    // folders.
    private sealed record Seen(string[] Folder, string? NoFolder, string? OtherCase, IReadOnlyList<string> Files, IReadOnlyList<string> Folders);
}
