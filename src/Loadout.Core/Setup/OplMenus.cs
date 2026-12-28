using System.Text.RegularExpressions;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Setup;

/// <summary>
/// The start-up menus pointed at the partition OPL uses now: each item and button that starts a file in a partition OPL left
/// starts the same file in the new one first, and keeps the old one as its next choice. Nothing is written here.
/// </summary>
/// <remarks>
/// <para>
/// Of an item's paths to one file, the one in the new partition comes first, where the first of them stood, and right after
/// it those in the partitions OPL left, the last one first. The launchers look whether a file is there before they start it,
/// so the old path starts the item where the new partition can't be read (one past 128 GiB with an old disk driver), and
/// where that one can't either, the oldest may. Every other path stays as written, in its order, so a second plan finds
/// nothing to do. FreeMcBoot's family and PS2BBL take three paths: an item that would need a fourth stays as it is.
/// </para>
/// <para>
/// A launcher the caller knows to reach the new partition needs fewer: one old path is enough, those in older partitions go,
/// and where there is no free place the last one too. Only then does what has no next choice change, in its own place: an
/// argument, and a path behind <c>$RUNKELF:</c>, the one form a launcher runs without looking whether the file is there
/// (PS2BBL's src/main.c CheckPath and Extended's src/loader_path.c, which hand it to <c>LoadExecPS2</c> and never come back),
/// so that no path after it is ever tried. OSDMenu and FreeMcBoot 1.8 look at every path to a file first (OSDMenu's
/// launcher/src/handler_pfs.c, launcher2.c's <c>file_exists</c>).
/// </para>
/// <para>
/// A path counts only as a file in such a partition in its launcher's own form (<c>hdd0:&lt;partition&gt;:pfs:/x</c>, OSDMenu's
/// <c>hdd0:&lt;partition&gt;/x</c> too, after <c>$RUNKELF:</c> as well; none for FunTuna, which has no hard disk driver), never
/// <c>:PATINFO</c>, the program in the partition's own header, and only when the new partition's folder lists that very
/// file, its capitals too. Drivers and the launcher's other settings are never touched.
/// </para>
/// </remarks>
public static partial class OplMenus
{
    // The paths FreeMcBoot's family and PS2BBL try for an item or a button.
    private const int Slots = 3;

    /// <summary>
    /// Plans the change on the PS2 <paramref name="setup"/> read, looking the files up through <paramref name="bay"/>.
    /// </summary>
    /// <param name="bay">The connection the folders are listed on.</param>
    /// <param name="setup">The read whose menus are planned.</param>
    /// <param name="from">The partitions OPL left, the one it left last first; <paramref name="to"/> among them is passed over.</param>
    /// <param name="to">The partition OPL uses.</param>
    /// <param name="pathsMayGo">
    /// Asked for each menu: true when its launcher surely reaches <paramref name="to"/> (<see cref="OplStarts.Reaches"/>), so what
    /// has no next choice may be changed, and old paths may go.
    /// </param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <param name="asked">
    /// The changes the user said yes to: whatever isn't an item or a button of one of them stays as it is and is told so. Null leaves
    /// nothing out, for a question to be made.
    /// </param>
    /// <exception cref="LoadoutBayException">The connection was lost (a failure Loadout Bay didn't answer with a status).</exception>
    public static Task<OplMenuPlan> PlanAsync(
        LoadoutBayClient bay, SetupSnapshot setup, IReadOnlyList<string> from, string to, Func<StartupMenu, bool> pathsMayGo, CancellationToken cancellationToken,
        IReadOnlyList<OplMenuChange>? asked = null) =>
        PlanAsync(folder => ListAsync(bay, to, folder, cancellationToken), setup, from, to, pathsMayGo, asked);

    /// <summary>
    /// The plan for the question before a move: <paramref name="to"/>, which isn't made yet, gets the files of the partition OPL
    /// leaves, the first of <paramref name="from"/>, so they are looked up there. It is the wider plan, as if every launcher
    /// reached the new partition: what stays after all (<see cref="PlanAsync(LoadoutBayClient, SetupSnapshot, IReadOnlyList{string}, string, Func{StartupMenu, bool}, CancellationToken)"/>
    /// once it is made) is told in the result. That plan changes more only in a menu that this one leaves alone as it would pass the
    /// 32 KB or the 512 files Loadout Bay reads, so the run changes no menu the question didn't name.
    /// </summary>
    /// <param name="bay">The connection the folders are listed on.</param>
    /// <param name="setup">The read whose menus are planned.</param>
    /// <param name="from">The partition OPL leaves, then those it left before, the last one first.</param>
    /// <param name="to">The new partition's name.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="LoadoutBayException">The connection was lost (a failure Loadout Bay didn't answer with a status).</exception>
    public static Task<OplMenuPlan> PlanBeforeMoveAsync(
        LoadoutBayClient bay, SetupSnapshot setup, IReadOnlyList<string> from, string to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentOutOfRangeException.ThrowIfZero(from.Count);
        return PlanAsync(folder => ListAsync(bay, from[0], folder, cancellationToken), setup, from, to, _ => true, null);
    }

    /// <summary>
    /// The plan before <paramref name="gone"/>, a partition OPL left, is removed: whatever of a menu starts a file from there starts the same file
    /// in <paramref name="to"/>, the partition OPL uses, and nothing names the one there any more. It starts nothing once the partition is gone, so
    /// it goes in every menu, whether or not the launcher is known to reach the other. What <paramref name="to"/> doesn't have stays as it is.
    /// </summary>
    /// <exception cref="LoadoutBayException">The connection was lost (a failure Loadout Bay didn't answer with a status).</exception>
    internal static Task<OplMenuPlan> PlanWithoutAsync(LoadoutBayClient bay, SetupSnapshot setup, string gone, string to, CancellationToken cancellationToken) =>
        PlanAsync(folder => ListAsync(bay, to, folder, cancellationToken), setup, [gone], to, _ => true, null, drops: true);

    /// <summary>
    /// The same two plans with nothing asked of the PS2, as far as the read of OPL's apps tells what is in the partition OPL uses: what is left to
    /// do there (<see cref="PlanAsync(LoadoutBayClient, SetupSnapshot, IReadOnlyList{string}, string, Func{StartupMenu, bool}, CancellationToken, IReadOnlyList{OplMenuChange})"/>
    /// without a leave), and with <paramref name="drops"/> what goes with the partition (<see cref="PlanWithoutAsync"/>).
    /// </summary>
    internal static OplMenuPlan PlanAsRead(SetupSnapshot setup, string left, string to, bool drops) => PlanAsRead(setup, [left], to, drops);

    /// <summary>The same of all the partitions OPL left, the last one first.</summary>
    internal static OplMenuPlan PlanAsRead(SetupSnapshot setup, IReadOnlyList<string> left, string to, bool drops)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var files = setup.Apps.SelectMany(app => app.Files).Select(file => file.Path).ToList();
        return PlanAsync(folder => Task.FromResult((NamesIn("hdd0:" + to, folder), (string?)null)), setup, left, to, _ => drops, null, drops).GetAwaiter().GetResult();

        // The files right in a folder of the partition, by their own names.
        HashSet<string> NamesIn(string root, string folder)
        {
            var under = FolderOf(root, folder) + "/";
            return [.. files.Where(path => path.StartsWith(under, StringComparison.Ordinal) && path.IndexOf('/', under.Length) < 0).Select(path => BayWire.UnescapeName(path[under.Length..]))];
        }
    }

    // list gives the names of the files in a folder of the partition that has them, or why it couldn't be listed.
    private static async Task<OplMenuPlan> PlanAsync(
        Func<string, Task<(HashSet<string> Files, string? Trouble)>> list, SetupSnapshot setup, IReadOnlyList<string> from, string to, Func<StartupMenu, bool> pathsMayGo,
        IReadOnlyList<OplMenuChange>? asked, bool drops = false)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentException.ThrowIfNullOrEmpty(to);
        ArgumentNullException.ThrowIfNull(pathsMayGo);
        var changes = new List<OplMenuChange>();
        var stays = new List<OplMenuStays>();
        var notThere = new List<OplMenuNotThere>();
        List<string> left = [.. from.Where(name => !Same(name, to)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (left.Count == 0)
        {
            return new OplMenuPlan(changes, stays);
        }

        var folders = new Dictionary<string, (HashSet<string> Files, string? Trouble)>(StringComparer.Ordinal);
        var added = new List<string>();
        foreach (var menu in StartupMenus.Of(setup).Menus)
        {
            var disk = menu.Launcher != StartupMenus.FunTuna;
            var slash = menu.Family == MenuFamily.OsdMenu;
            DiskFile? Old(string value) => disk && Read(value, slash) is { } file && Place(file, left) >= 0 ? file : null;

            var files = menu.Paths.Select(path => FileOf(menu, setup.File(path))).ToList();
            var naming = Naming(files, value => Old(value) is not null, menu.IsButtons, setup);
            if (menu.ReadOnly is { } why)
            {
                // Its items by name; "programs" where only the text tells that it names such a partition; nothing for a file not read.
                if (naming.Count > 0 || files.Exists(file => file.Names(value => Old(value) is not null)))
                {
                    stays.Add(new OplMenuStays(menu, naming.Count > 0 ? FilesTexts.MenuItemsNamed(naming) : FilesTexts.SomePrograms, why));
                }
                else if (files.Exists(file => file.Content is null))
                {
                    stays.Add(new OplMenuStays(menu, string.Empty, why));
                }

                continue;
            }

            // Each file's folder in the partition, listed once for all menus.
            string? trouble = null;
            foreach (var folder in files.SelectMany(file => file.Values).Select(Old).OfType<DiskFile>().Select(file => file.Folder).Distinct(StringComparer.Ordinal))
            {
                if (!folders.TryGetValue(folder, out var listed))
                {
                    folders[folder] = listed = await list(folder).ConfigureAwait(false);
                }

                trouble ??= listed.Trouble;
            }

            if (trouble is not null)
            {
                stays.Add(new OplMenuStays(menu, FilesTexts.MenuItemsNamed(naming), trouble));
                continue;
            }

            var edit = new Edit(value => disk ? Read(value, slash) : null, file => folders.TryGetValue(file.Folder, out var listed) && listed.Files.Contains(file.Name), left, to, pathsMayGo(menu), Asked(menu, asked), drops, setup);
            List<Launchers> after = [.. files.Select(edit.Of)];
            if (edit.NotThere.Count > 0)
            {
                notThere.Add(new OplMenuNotThere(menu, edit.NotThere));
            }

            if (edit.StayingItems.Count + edit.StayingButtons.Count > 0)
            {
                stays.Add(new OplMenuStays(
                    menu,
                    FilesTexts.MenuItemsNamed([.. edit.StayingItems, .. edit.StayingStarts]),
                    FilesTexts.StillStartsFromOld(menu.Launcher, edit.StayingItems, edit.StayingButtons))
                {
                    StartsFromOld = edit.StayFromLast,
                });
            }

            if (edit.StayingArgs.Count > 0)
            {
                stays.Add(new OplMenuStays(menu, FilesTexts.MenuItemsNamed(edit.StayingArgs), FilesTexts.StillUsesOld(menu.Launcher, edit.StayingArgs)));
            }

            List<string> changed = [.. edit.Items, .. edit.Starts];
            if (changed.Count == 0)
            {
                continue;
            }

            if (!files.Zip(after).All(pair => StillReads(pair.First, pair.Second)))
            {
                stays.Add(new OplMenuStays(menu, FilesTexts.MenuItemsNamed(changed), "Loadout can't read every line of " + LauncherConfigs.FileName(menu.Paths[0]) + ", so it changes nothing in " + menu.Title + "."));
            }
            else if (menu.Paths.Zip(after).Where(pair => pair.Second.ToBytes().Length > SetupSaver.MaxMenuBytes).Select(pair => pair.First).FirstOrDefault() is { } tooLong)
            {
                stays.Add(new OplMenuStays(menu, FilesTexts.MenuItemsNamed(changed), FilesTexts.MenuWouldBeTooLong(LauncherConfigs.FileName(tooLong), menu.IsButtons, edit.ChangeFromLast)));
            }
            else if (MenuTargets.GuardOver(setup.Info, [.. added, .. edit.Added]))
            {
                stays.Add(new OplMenuStays(menu, FilesTexts.MenuItemsNamed(changed), SetupSaver.TooManyFiles));
            }
            else
            {
                added.AddRange(edit.Added);
                var bytes = new Dictionary<string, byte[]?>();
                for (var at = 0; at < after.Count; at++)
                {
                    bytes[menu.Paths[at]] = after[at].ToBytes();
                }

                changes.Add(new OplMenuChange(menu, bytes, changed) { Keys = edit.Keys, Firsts = edit.Firsts });
            }
        }

        // OSDMenu's MBR starts programs by lines of its own, which no menu here reads and the guard never changes.
        stays.AddRange(setup.Info.Launchers
            .Where(launcher => launcher.Kind == LauncherConfigs.OsdmbrKind)
            .Select(launcher => launcher.ConfigPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => setup.File(path).Content is { } content && MenuTargets.GuardValues(content).Any(value => Read(value, slash: true) is { } file && Place(file, left) >= 0))
            .Select(path => new OplMenuStays(null, FilesTexts.SomePrograms, FilesTexts.FileStillStartsFromOld(SetupSaver.Named(path))) { File = path }));
        return new OplMenuPlan(changes, stays) { NotThere = notThere };
    }

    // The keys of what of a menu the user said yes to, by its files, as a card or a stick that is out leaves the rest of them; null for all of it.
    private static HashSet<string>? Asked(StartupMenu menu, IReadOnlyList<OplMenuChange>? asked) =>
        asked is null ? null
        : [.. asked.Where(change => change.Menu.Launcher == menu.Launcher && change.Menu.Paths.Intersect(menu.Paths, StringComparer.OrdinalIgnoreCase).Any()).SelectMany(change => change.Keys)];

    /// <summary>
    /// An item's or a button's <paramref name="paths"/> by the rule (see the remarks): the same ones when nothing is to
    /// change, null when it stays as it is for want of a free place or a next choice, or as Loadout Bay couldn't read the new
    /// path. With <paramref name="drops"/> none of the old paths stays.
    /// </summary>
    private static List<string>? Repointed(
        IReadOnlyList<string> paths, Func<string, DiskFile?> read, Func<DiskFile, bool> held, IReadOnlyList<string> left, string to, int slots, bool pathsMayGo, bool drops)
    {
        var files = paths.Select(read).ToList();
        var result = new List<string>();
        var old = new List<int>();
        var done = new HashSet<DiskFile.Program>();
        for (var at = 0; at < paths.Count; at++)
        {
            // The paths to this very program in the new partition and in those OPL left.
            var group = files[at] is not { } file || !held(file) ? []
                : Enumerable.Range(0, paths.Count).Where(other => files[other] is { } one && one.Starts == file.Starts && (Same(one.Partition, to) || Place(one, left) >= 0)).ToList();
            if (!group.Contains(at) || !group.Exists(other => Place(files[other]!, left) >= 0))
            {
                result.Add(paths[at]);
                continue;
            }

            // One that is run without a look, and is the new partition's already: whatever comes after it is never tried.
            var unseen = files[at]!.Starts.Kelf;
            if (unseen && Place(files[group[0]]!, left) < 0)
            {
                if (!drops || Place(files[at]!, left) < 0)
                {
                    result.Add(paths[at]);
                }

                continue;
            }

            if (unseen && !pathsMayGo)
            {
                return null;
            }

            if (!done.Add(files[at]!.Starts))
            {
                continue;
            }

            // The first path in each of the partitions OPL left, the last one's first.
            var olds = group.Where(other => Place(files[other]!, left) >= 0).OrderBy(other => Place(files[other]!, left)).DistinctBy(other => Place(files[other]!, left)).ToList();
            var there = group.Where(other => Place(files[other]!, left) < 0).ToList();
            var now = files[there.Count > 0 ? there[0] : group[0]]!.In(to);
            if (now.Length > LauncherValue.MaxLength || LauncherValue.Reads(now) != GuardReading.File)
            {
                return null;
            }

            result.Add(now);
            foreach (var other in unseen || drops ? [] : olds.Take(pathsMayGo ? 1 : olds.Count))
            {
                old.Add(result.Count);
                result.Add(paths[other]);
            }
        }

        // An item with more paths than that already (PS2BBL Extended's) keeps as many.
        for (var most = Math.Max(slots, paths.Count); result.Count > most; old.RemoveAt(old.Count - 1))
        {
            if (!pathsMayGo)
            {
                return null;
            }

            result.RemoveAt(old[^1]);
        }

        return result;
    }

    /// <summary>
    /// Whether a file still reads as its menu after the change: every line by its launcher's rules, with the same items and
    /// buttons in the same order, and no value Loadout Bay's guard can't read that wasn't there.
    /// </summary>
    internal static bool StillReads(Launchers before, Launchers after) =>
        after.Strict
        && after.Order.SequenceEqual(before.Order)
        && !after.Values.Except(before.Values, StringComparer.Ordinal).Any(LauncherValue.Unparses);

    // The place of a file's partition among those OPL left, the last one 0; -1 for another partition.
    private static int Place(DiskFile file, IReadOnlyList<string> left)
    {
        for (var at = 0; at < left.Count; at++)
        {
            if (Same(left[at], file.Partition))
            {
                return at;
            }
        }

        return -1;
    }

    // The items and buttons that start something, or have an argument, in a partition OPL left.
    private static List<string> Naming(IReadOnlyList<Launchers> files, Func<string, bool> old, bool ps2bbl, SetupSnapshot setup) =>
        [.. files.SelectMany(file => file.Items.Where(item => item.Paths.Concat(item.Args).Any(old)).Select(item => item.Name))
            .Concat(files.SelectMany(file => file.Buttons.Where(button => button.Paths.Any(old)).Select(button => Starts(button, old, ps2bbl, setup))))
            .Distinct(StringComparer.Ordinal)];

    // A button by what it starts, its own NAME_ in PS2BBL Extended first: "Open PS2 Loader (no button)", "Loadout Bay (L2)".
    private static string Starts(ButtonEntry button, Func<string, bool> old, bool ps2bbl, SetupSnapshot setup) =>
        (button.Name is { Length: > 0 } name ? name : MenuTargets.Named(button.Paths.First(old), [], setup).Name)
        + " (" + (button.Key.Equals("AUTO", StringComparison.OrdinalIgnoreCase) ? "no button" : ps2bbl ? Ps2bblFile.ButtonName(button.Key) : button.Key) + ")";

    private static Launchers FileOf(StartupMenu menu, SetupFile file) =>
        file.Content is not { } content ? new Launchers(null, null, null)
        : menu.Family is { } family ? new Launchers(MenuFile.Parse(family, content), null, content)
        : new Launchers(null, Ps2bblFile.Parse(content), content);

    // The names of the files in a folder of a partition, none where it isn't there; else why it couldn't be listed.
    private static async Task<(HashSet<string> Files, string? Trouble)> ListAsync(LoadoutBayClient bay, string partition, string folder, CancellationToken cancellationToken)
    {
        var path = FolderOf("hdd0:" + partition, folder);
        if (!BayWire.IsPath(path))
        {
            return ([], null);
        }

        try
        {
            var entries = await bay.ListPathAsync(path, allNames: true, cancellationToken).ConfigureAwait(false);
            return ([.. entries.Where(entry => !entry.IsFolder).Select(entry => entry.Name)], null);
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
        {
            return ([], null);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return ([], ex.Message);
        }
    }

    // A folder under a root in the PATH commands' form.
    private static string FolderOf(string root, string folder) =>
        string.Join('/', folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(BayWire.EscapeName).Prepend(root));

    // A value as a file on the hard disk; null for any other. The disk's driver skips the spaces before a partition's name.
    private static DiskFile? Read(string value, bool slash)
    {
        var match = DiskValue().Match(value);
        if (!match.Success || (!slash && match.Groups["form"].Length == 0))
        {
            return null;
        }

        var names = match.Groups["inner"].Value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return names.Length == 0 || value.EndsWith('/') ? null
            : new DiskFile(
                match.Groups["head"].Value,
                match.Groups["partition"].Value,
                value[match.Groups["form"].Index..],
                new DiskFile.Program(match.Groups["kelf"].Success, string.Join('/', names)));
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^(?<head>(?<kelf>\\$RUNKELF:)?hdd0: *)(?<partition>[^:/ ][^:/]*)(?<form>:pfs:|(?=/))(?<inner>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex DiskValue();

    // A file on the hard disk as a launcher's value names it: what comes before the partition's name, that name, the rest, and
    // the program it is wherever that lies.
    private sealed record DiskFile(string Head, string Partition, string Rest, DiskFile.Program Starts)
    {
        public string Folder => Starts.Path.LastIndexOf('/') is var slash and >= 0 ? Starts.Path[..slash] : string.Empty;

        public string Name => Starts.Path[(Starts.Path.LastIndexOf('/') + 1)..];

        // The same value in another partition.
        public string In(string partition) => Head + partition + Rest;

        // A path in its partition, one '/' between names, and whether it runs as a KELF.
        internal readonly record struct Program(bool Kelf, string Path);
    }

    /// <summary>A launcher's file as read by its rules: a menu or PS2BBL's buttons; neither for one Loadout Bay couldn't read.</summary>
    internal sealed record Launchers(MenuFile? Menu, Ps2bblFile? Ps2bbl, byte[]? Content)
    {
        public bool Strict => Menu?.Strict ?? Ps2bbl?.Strict ?? false;

        public IReadOnlyList<MenuItem> Items => [.. (Menu?.Items ?? []).Where(item => !item.IsSeparator)];

        public IReadOnlyList<ButtonEntry> Buttons => Menu?.Buttons ?? Ps2bbl?.Entries ?? [];

        // What tells the file's items and buttons, in their order.
        public IEnumerable<(int Number, string Name)> Order =>
            (Menu?.Items ?? []).Select(item => (item.Number, item.Name)).Concat(Buttons.Select(button => (0, button.Key + "=" + button.Name)));

        public IEnumerable<string> Values => Items.SelectMany(item => item.Paths.Concat(item.Args)).Concat(Buttons.SelectMany(button => button.Paths));

        public byte[] ToBytes() => Menu?.ToBytes() ?? Ps2bbl!.ToBytes();

        // Whether the text of a file whose items don't tell it all names such a partition.
        public bool Names(Func<string, bool> old) => Content is not null && !Strict && MenuTargets.GuardValues(Content).Any(old);
    }

    // One menu's change, file by file: what changes in it and what stays for want of a free place, each once.
    private sealed class Edit(
        Func<string, DiskFile?> read, Func<DiskFile, bool> held, IReadOnlyList<string> left, string to, bool pathsMayGo, HashSet<string>? asked, bool drops, SetupSnapshot setup)
    {
        public List<string> Items { get; } = [];

        // What tells the items and buttons that change in another read of the menu.
        public List<string> Keys { get; } = [];

        // Of those that change, the partition OPL left that the first path is in, where it is in one.
        public List<(string Partition, bool Button)> Firsts { get; } = [];

        // What changes in the files before this one: a menu kept in two files alike, as FreeMcBoot on both memory cards, counts once.
        private HashSet<string> _counted = [];

        // The items and buttons that start a file from the partition OPL left last that the new one doesn't have.
        public List<string> NotThere { get; } = [];

        // The buttons that change, by what they start.
        public List<string> Starts { get; } = [];

        public List<string> StayingItems { get; } = [];

        // Whether each item and button that stays starts a file that is there from the partition OPL left last, not from an older one.
        public bool StayFromLast { get; private set; } = true;

        // The same of those that change.
        public bool ChangeFromLast { get; private set; } = true;

        // The items, changed or not, whose argument stays.
        public List<string> StayingArgs { get; } = [];

        // The buttons that stay, by their names, and by what they start.
        public List<string> StayingButtons { get; } = [];

        public List<string> StayingStarts { get; } = [];

        // The values written that weren't there.
        public List<string> Added { get; } = [];

        public Launchers Of(Launchers file)
        {
            _counted = [.. Keys];
            return file.Menu is { } menu ? file with { Menu = Of(menu) } : file with { Ps2bbl = Of(file.Ps2bbl!) };
        }

        private MenuFile Of(MenuFile menu)
        {
            var slots = menu.Family == MenuFamily.OsdMenu ? int.MaxValue : Slots;
            for (var index = 0; index < menu.Items.Count; index++)
            {
                var item = menu.Items[index];
                if (item.IsSeparator)
                {
                    continue;
                }

                if (item.Paths.Any(IsNotThere))
                {
                    Note(NotThere, item.Name);
                }

                var key = "item " + item.Name;
                var repointed = Repointed(item.Paths, read, held, left, to, slots, pathsMayGo, drops);
                if (repointed is not { } paths || (!IsAsked(key) && !repointed.SequenceEqual(item.Paths, StringComparer.Ordinal)))
                {
                    Note(StayingItems, item.Name);
                    StayFromLast &= FromLast(item.Paths);
                    continue;
                }

                // The program is told one file, with no next choice: the old one, which is there, unless the new one surely is too.
                IReadOnlyList<string> now = [.. item.Args.Select(Replaced)];
                var args = pathsMayGo && IsAsked(key) ? now : item.Args;
                if (Changes(item.Paths, paths) | Changes(item.Args, args))
                {
                    menu = (paths.Count == 0 ? menu : menu.WithPaths(index, paths)).WithArgs(index, args);
                    Note(Items, item.Name);
                    First(item.Paths, button: false, key);
                    ChangeFromLast &= FromLast(item.Paths);
                    Note(Keys, key);
                }

                if (!now.SequenceEqual(args, StringComparer.Ordinal))
                {
                    Note(StayingArgs, item.Name);
                }
            }

            foreach (var button in menu.Buttons)
            {
                Looks(button, ps2bbl: false);
                if (Repointed(button.Paths, read, held, left, to, slots, pathsMayGo, drops) is not { } paths || Unasked(button, paths))
                {
                    Stays(button, ps2bbl: false);
                }
                else if (Changes(button.Paths, paths))
                {
                    menu = menu.WithButtonPaths(button.Key, paths);
                    Changed(button, ps2bbl: false);
                }
            }

            return menu;
        }

        private Ps2bblFile Of(Ps2bblFile file)
        {
            foreach (var each in file.Entries)
            {
                var button = each;
                Looks(button, ps2bbl: true);
                if (drops && file.HasArgs(button.Key) && Doubles(button.Paths) is { Count: > 0 } doubles)
                {
                    // An entry that goes takes its ARG_ lines along, and the others keep theirs.
                    file = file.WithoutPaths(button.Key, doubles);
                    Changed(button, ps2bbl: true);
                    button = file.Entries.Single(entry => entry.Key == each.Key);
                }

                var paths = Repointed(button.Paths, read, held, left, to, Slots, pathsMayGo, drops);
                if (paths is not null && file.HasArgs(button.Key) && Changes(button.Paths, paths, count: false))
                {
                    // PS2BBL Extended's ARG_ lines go with an entry's number: a path only ever takes another's very place.
                    paths = pathsMayGo ? InPlace(button.Paths) : null;
                }

                if (paths is null || Unasked(button, paths))
                {
                    Stays(button, ps2bbl: true);
                }
                else if (Changes(button.Paths, paths))
                {
                    file = file.WithPaths(button.Key, paths);
                    Changed(button, ps2bbl: true);
                }
            }

            return file;
        }

        private bool IsAsked(string key) => asked is null || asked.Contains(key);

        private bool Unasked(ButtonEntry button, IReadOnlyList<string> paths) => !IsAsked(KeyOf(button)) && !paths.SequenceEqual(button.Paths, StringComparer.Ordinal);

        private static string KeyOf(ButtonEntry button) => "button " + button.Key;

        private bool IsNotThere(string value) => read(value) is { } file && Place(file, left) == 0 && !held(file);

        private void Looks(ButtonEntry button, bool ps2bbl)
        {
            if (button.Paths.Any(IsNotThere))
            {
                Note(NotThere, OplMenus.Starts(button, IsNotThere, ps2bbl, setup));
            }
        }

        // The paths to a file in the partition OPL left that has a path in the new one beside it.
        private List<string> Doubles(IReadOnlyList<string> paths) =>
        [
            .. paths.Where(path => read(path) is { } file && Place(file, left) >= 0 && held(file)
                && paths.Any(other => read(other) is { } one && one.Starts == file.Starts && Same(one.Partition, to))),
        ];

        // Each path with the new partition's in its place; null where one is there twice then.
        private List<string>? InPlace(IReadOnlyList<string> paths)
        {
            List<string> result = [.. paths.Select(Replaced)];
            return result.Distinct(StringComparer.Ordinal).Count() == result.Count ? result : null;
        }

        private string Replaced(string value) =>
            read(value) is { } file && Place(file, left) >= 0 && held(file) && file.In(to) is { Length: <= LauncherValue.MaxLength } now && LauncherValue.Reads(now) == GuardReading.File
                ? now
                : value;

        private bool Changes(IReadOnlyList<string> before, IReadOnlyList<string> after, bool count = true)
        {
            if (count)
            {
                Added.AddRange(after.Except(before, StringComparer.Ordinal));
            }

            return !before.SequenceEqual(after, StringComparer.Ordinal);
        }

        private void Changed(ButtonEntry button, bool ps2bbl)
        {
            Note(Starts, Named(button, ps2bbl));
            First(button.Paths, button: true, KeyOf(button));
            Note(Keys, KeyOf(button));
            ChangeFromLast &= FromLast(button.Paths);
        }

        private void First(IReadOnlyList<string> paths, bool button, string key)
        {
            if (!_counted.Contains(key) && paths.Count > 0 && read(paths[0]) is { } file && Place(file, left) is var at and >= 0)
            {
                Firsts.Add((left[at], button));
            }
        }

        private void Stays(ButtonEntry button, bool ps2bbl)
        {
            Note(StayingButtons, MenuTargets.ButtonWords(ps2bbl, button.Key));
            Note(StayingStarts, Named(button, ps2bbl));
            StayFromLast &= FromLast(button.Paths);
        }

        private bool FromLast(IReadOnlyList<string> paths) => paths.Any(value => read(value) is { } file && Place(file, left) == 0 && held(file));

        private string Named(ButtonEntry button, bool ps2bbl) =>
            OplMenus.Starts(button, value => read(value) is { } file && Place(file, left) >= 0 && held(file), ps2bbl, setup);

        private static void Note(List<string> names, string name)
        {
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }
    }
}
