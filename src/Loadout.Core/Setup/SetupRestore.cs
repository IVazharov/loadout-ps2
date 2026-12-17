using System.Globalization;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>
/// A version Restore can bring back, as the version picker lists it: <see cref="Label"/> ("Before your last change, 28
/// Nov 2026, 11:08 · on the PS2", "… · on the PS2 and on this PC" when its copy on this PC holds the same, "Before your
/// last change · on the PS2" when its date isn't known, "As it was on 27 Nov 2026 at 10:42 · on this PC"; words that stay
/// true after a restore, which leaves a backup and a copy too; two in the same minute "Just after the change of 28 Nov 2026 at
/// 20:23 · on the PS2 and on this PC" and "Just before the change of 28 Nov 2026 at 20:23 · on this PC"), ending " · the same as the file now", " · Loadout Bay could
/// no longer be started" or " · can't be read safely" when not <see cref="Enabled"/>), whether it is the backup Loadout
/// Bay keeps on the PS2, and the files it puts back, by path, in
/// the order they are written (a file without a version to go back to stays as it is). <see cref="When"/> is the time
/// of the save that replaced it, which its label shows; null for the backup on the PS2 when no copy on this PC dates it.
/// </summary>
public sealed record RestoreVersion(string Label, bool OnPs2, IReadOnlyDictionary<string, byte[]?> Files, bool Enabled)
{
    public DateTimeOffset? When { get; init; }

    /// <summary>
    /// The file of this version's copy on this PC (its save's copy of the first file it puts back), which "Show this copy
    /// in its folder" selects; for the backup on the PS2, the copy on this PC that holds the same; null without one.
    /// </summary>
    public string? CopyFile { get; init; }

    /// <summary>True when every file it puts back holds what the PS2 has now: listed, but disabled, as it would change nothing.</summary>
    public bool SameAsNow { get; init; }

    /// <summary>
    /// The side of its minute's first change, for one of two versions dated in the same minute by two saves (U2): its
    /// label says "Just after the change of …" or "Just before the change of …", and so does the result of its restore
    /// (<see cref="OplTexts.Back"/>); <see cref="RestoreSide.None"/> for any other.
    /// </summary>
    public RestoreSide Side { get; init; }
}

/// <summary>Which side of its minute's first change a <see cref="RestoreVersion"/> is on (<see cref="RestoreVersion.Side"/>).</summary>
public enum RestoreSide
{
    /// <summary>Not one of two versions dated in the same minute.</summary>
    None,

    /// <summary>The file as it was just before the minute's first change.</summary>
    JustBefore,

    /// <summary>The file as that change left it, which the minute's next change replaced.</summary>
    JustAfter,
}

/// <summary>
/// What Restore lists (<see cref="SetupRestore.VersionsAsync"/>): the <see cref="Versions"/>, newest first, and how many
/// saves' copies on this PC it <see cref="LeftOut"/>, each with a copy changed, deleted or that couldn't be read as the
/// list was made; both from the same read of the copies, so the question's note counts every save the list dropped.
/// </summary>
public sealed record RestoreList(IReadOnlyList<RestoreVersion> Versions, int LeftOut);

/// <summary>
/// Restore previous settings… and Restore previous menu… (the spec's "Copies on this PC, and Restore"): whether they are
/// offered, the versions to go back to, and the question with its picker. Restoring a version is
/// <see cref="SetupSaver.SaveAsync"/> with <see cref="SaveRequest.Restore"/> and the version's files, so the file it
/// replaces becomes the new backup and gets its own copy on this PC.
/// </summary>
public static class SetupRestore
{
    /// <summary>The version picker's label.</summary>
    public const string PickerLabel = "Version";

    // Labels that stay true after a restore too, which leaves a backup on the PS2 and a copy on this PC as a save does.
    private const string BeforeLast = "Before your last change";

    private const string OnThePs2 = " · on the PS2";

    private const string OnBoth = " · on the PS2 and on this PC";

    private const string AsItWas = "As it was on ";

    private const string OnThisPc = " · on this PC";

    private const string JustBefore = "Just before the change of ";

    private const string JustAfter = "Just after the change of ";

    private const string CantRead = " · can't be read safely";

    private const string NoWay = " · Loadout Bay could no longer be started";

    private const string SameAsTheFile = " · the same as the file now";

    private const string SameAsTheFiles = " · the same as the files now";

    /// <summary>
    /// True while one of <paramref name="paths"/> has a backup on the PS2, as <paramref name="snapshot"/> read it, or a
    /// copy on this PC that can be restored (<see cref="SetupCopies.Restorable"/>).
    /// </summary>
    public static bool Offered(SetupSnapshot snapshot, IReadOnlyList<string> paths, SetupCopyStore store)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(store);
        return paths.Any(path => snapshot.File(path).HasBak || SetupCopies.Restorable(store, path).Count > 0);
    }

    /// <summary>
    /// The versions of <paramref name="paths"/> to go back to, newest first: the backups Loadout Bay keeps of the files the
    /// newest save on record replaced, each that still has one (with no save on record, of every file that has one), read
    /// through <paramref name="bay"/>, as "Before your last change, 27 Nov 2026, 11:08 · on the PS2" dated by that save
    /// ("Before your last change · on the PS2", first, with none on record); a save replaced a file when that file's backup
    /// has the SHA-256 of the copy that save kept (its record's, the copy's file there or not), so one that wrote nothing
    /// (no room, a refusal) never counts, even once the file changed since. And one version per save among the copies on
    /// this PC whose every copy of these files still holds what its record names as it is read (a save one of whose copies
    /// doesn't, or can't be read, is left out whole, and <see cref="RestoreList.LeftOut"/> counts it, from that same read),
    /// each with that save's copies of these files ("As it was on 26 Nov 2026 at 18:03 · on
    /// this PC", its <see cref="RestoreVersion.CopyFile"/> the copy). A version whose files hold what the PS2 has now, which
    /// would change nothing, is disabled (" · the same as the file now"); else when <paramref name="readable"/> refuses one
    /// of its files, or one is empty (" · can't be read safely"), or when the refuse rule would refuse it on the PS2
    /// <paramref name="snapshot"/> holds (" · Loadout Bay could no longer be started"). Each version is listed once: of two
    /// that put back the same files with the same bytes, the first in this order stays, and the backup on the PS2 folds in
    /// its copy on this PC (" · on the PS2 and on this PC", with the copy's file).
    /// </summary>
    /// <exception cref="LoadoutBayException">A backup couldn't be read: the message says so in plain words, and a lost connection as it was.</exception>
    public static async Task<RestoreList> VersionsAsync(
        LoadoutBayClient bay,
        SetupSnapshot snapshot,
        IReadOnlyList<string> paths,
        SetupCopyStore store,
        Func<byte[], bool> readable,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(readable);
        var versions = new List<RestoreVersion>();

        // Every backup on the PS2 of these files.
        var backups = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Where(path => snapshot.File(path).HasBak))
        {
            try
            {
                backups[path] = await WholeFile.ReadAsync(bay, path + ".bak", cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                // Gone since the read: that file has no backup to go back to.
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                throw new LoadoutBayException(Unreadable(path, ex.Message), ex.Status, ex);
            }
        }

        // A save counts for a file when the file's backup is the copy that save kept: Loadout Bay makes the old file the
        // backup, and the copy is that old file. A save that wrote nothing (no room, a refusal, a card taken out, a later
        // file's copy that failed) left an older save's backup, whatever the file holds now. The last save is the newest
        // that counts for one of these files, and its version holds the backups it counts for; with none, every backup.
        var counted = backups
            .Select(backup => (Path: backup.Key, Sha256: SetupSaver.Sha256(backup.Value)))
            .SelectMany(backup => store.For(backup.Path).Where(copy => string.Equals(copy.Sha256, backup.Sha256, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var newest = counted.OrderByDescending(copy => copy.Saved).FirstOrDefault();
        var last = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (backups.TryGetValue(path, out var backup)
                && (newest is null || counted.Exists(copy => copy.SaveId == newest.SaveId && string.Equals(copy.Ps2Path, path, StringComparison.OrdinalIgnoreCase))))
            {
                last[path] = backup;
            }
        }

        if (last.Count > 0)
        {
            // Dated by the save on record that made it the backup, when there is one.
            var label = newest is null ? BeforeLast : BeforeLast + ", " + Day(newest.Saved);
            versions.Add(Version(label + OnThePs2, onPs2: true, last, snapshot, readable) with { When = newest?.Saved });
        }

        // The copies on this PC, a version per save, newest first: only a save whose every copy of these files could be
        // read whole, so a version never puts back half of a save, and the others counted by that same read (Saves).
        var (whole, leftOut) = Saves(store, paths);
        foreach (var (save, files) in whole.OrderByDescending(each => each.Save.Max(copy => copy.Saved)).ThenByDescending(each => each.Save.Key, StringComparer.Ordinal))
        {
            if (files.Count > 0)
            {
                var saved = save.Max(copy => copy.Saved);
                var file = save.First(copy => files.ContainsKey(copy.Ps2Path)).File;
                versions.Add(Version(AsItWas + At(saved) + OnThisPc, onPs2: false, files, snapshot, readable) with { When = saved, CopyFile = file });
            }
        }

        // Newest first: the backup on the PS2 with no date before all, and before its own save's copy on this PC, which it
        // then names ("· on the PS2 and on this PC") and whose file it shows.
        var listed = new List<RestoreVersion>();
        foreach (var version in versions.OrderByDescending(version => version.When ?? DateTimeOffset.MaxValue).ThenBy(version => version.OnPs2 ? 0 : 1))
        {
            var same = listed.FindIndex(other => SameFiles(other.Files, version.Files));
            if (same < 0)
            {
                listed.Add(version);
            }
            else if (listed[same] is { OnPs2: true, CopyFile: null } backup && !version.OnPs2)
            {
                var at = backup.Label.IndexOf(OnThePs2, StringComparison.Ordinal);
                listed[same] = backup with { Label = backup.Label[..at] + OnBoth + backup.Label[(at + OnThePs2.Length)..], CopyFile = version.CopyFile };
            }
        }

        return new RestoreList(SameMinute(listed), leftOut);
    }

    /// <summary>
    /// <see cref="VersionsAsync"/> through Loadout Bay at <paramref name="host"/>, on a connection of its own made in PS2
    /// Setup's turn of Loadout Bay (<see cref="BayTurn"/>, <see cref="BayUse.Setup"/>) and closed, with the turn given back,
    /// as soon as the versions are read: <paramref name="waiting"/> hears the wait as
    /// <see cref="BayTurn.TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/> says, and <paramref name="stopWaiting"/>
    /// (the page's Cancel) stops only the wait: null, nothing read. Once the turn comes, the read isn't stopped.
    /// </summary>
    /// <exception cref="LoadoutBayException">Loadout Bay couldn't be reached, or as <see cref="VersionsAsync"/>.</exception>
    public static async Task<RestoreList?> VersionsInTurnAsync(
        BayTurn turn,
        IProgress<BayUse?>? waiting,
        string host,
        SetupSnapshot snapshot,
        IReadOnlyList<string> paths,
        SetupCopyStore store,
        Func<byte[], bool> readable,
        CancellationToken stopWaiting,
        int port = BayWire.Port)
    {
        ArgumentNullException.ThrowIfNull(turn);

        // The caller's context is kept, as the page's own code would keep it.
        using var held = await turn.TakeOrNullAsync(BayUse.Setup, waiting, stopWaiting).ConfigureAwait(true);
        if (held is null)
        {
            return null;
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host, port).ConfigureAwait(true);
        return await VersionsAsync(bay, snapshot, paths, store, readable, CancellationToken.None).ConfigureAwait(true);
    }

    // Two versions dated in the same minute by two saves within it (not one save's backup and copies) are told apart by the side of that minute's first
    // change (U2): the older, the file just before it, "Just before the change of 28 Nov 2026 at 20:23", the newer, the file
    // the next change replaced, "Just after the change of 28 Nov 2026 at 20:23", each with its place and its reason.
    // Both stay true after a restore, which is a change of its own minute. Three or more in a minute keep their labels.
    // Each keeps its side (RestoreVersion.Side), so the restore's result says the same (OplTexts.Back).
    private static List<RestoreVersion> SameMinute(List<RestoreVersion> listed)
    {
        foreach (var pair in listed.Where(version => version.When is not null).GroupBy(version => At(version.When!.Value)).Where(minute => minute.Count() == 2 && minute.First().When != minute.Last().When))
        {
            var (newer, older) = (pair.First(), pair.Last());
            listed[listed.IndexOf(newer)] = newer with { Label = JustAfter + pair.Key + Place(newer.Label), Side = RestoreSide.JustAfter };
            listed[listed.IndexOf(older)] = older with { Label = JustBefore + pair.Key + Place(older.Label), Side = RestoreSide.JustBefore };
        }

        return listed;
    }

    // A label's place and reason: " · on the PS2 and on this PC", " · on this PC · the same as the file now".
    private static string Place(string label) => label[label.IndexOf(" · on ", StringComparison.Ordinal)..];

    /// <summary>
    /// The Restore dialog's link for <paramref name="version"/> (C3): "Show this copy in its folder" with its copy's file
    /// (<see cref="RestoreVersion.CopyFile"/>) while that file is there under <paramref name="root"/>, the folder of
    /// copies on this PC, which Explorer then opens with the file selected; else "Open the folder of copies" with the
    /// root while it is there; null when it isn't. Nothing outside the root is ever named, and never to be opened itself.
    /// </summary>
    public static (string Text, string Path, bool Select)? FolderLink(RestoreVersion version, string root)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentException.ThrowIfNullOrEmpty(root);
        var folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
        if (version.CopyFile is { } copy && System.IO.Path.GetFullPath(copy) is var file
            && file.StartsWith(folder + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
        {
            return ("Show this copy in its folder", file, true);
        }

        return Directory.Exists(folder) ? ("Open the folder of copies", folder, false) : null;
    }

    // The saves with copies of these paths on this PC, each copy read once: those whose every copy still holds the bytes
    // its record names, with those bytes by path in the order of the paths, and how many others there are, each with a
    // copy changed, deleted or that can't be opened as it is read; so what is listed and what is counted (the question's
    // last sentence) come from the same read, and a copy that can't be read a moment later is never dropped uncounted.
    private static (List<(IGrouping<string, SetupCopy> Save, Dictionary<string, byte[]?> Files)> Whole, int LeftOut) Saves(SetupCopyStore store, IReadOnlyList<string> paths)
    {
        var saves = paths.SelectMany(store.For).GroupBy(copy => copy.SaveId, StringComparer.Ordinal).ToList();
        var whole = new List<(IGrouping<string, SetupCopy> Save, Dictionary<string, byte[]?> Files)>();
        foreach (var save in saves)
        {
            var read = save.Select(copy => (Copy: copy, Content: Bytes(copy))).ToList();
            if (read.TrueForAll(each => each.Content is not null))
            {
                var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in paths)
                {
                    // A save that kept no copy of this path (OPL's settings file alone, say) leaves it out: Find then gives
                    // the tuple's default, whose Copy is null.
                    if (read.Find(each => string.Equals(each.Copy.Ps2Path, path, StringComparison.OrdinalIgnoreCase)) is { Copy: not null } found)
                    {
                        files[path] = found.Content;
                    }
                }

                whole.Add((save, files));
            }
        }

        return (whole, saves.Count - whole.Count);
    }

    /// <summary>
    /// The version the picker opens on, of <paramref name="versions"/> as <see cref="VersionsAsync"/> lists them (newest
    /// first): the backup on the PS2 from before the last save when it can be restored, so one click does what it did
    /// before; else the first that can be; 0 for none.
    /// </summary>
    public static int DefaultChoice(IReadOnlyList<RestoreVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var list = versions.ToList();
        var backup = list.FindIndex(version => version.OnPs2 && version.Enabled);
        return backup >= 0 ? backup : Math.Max(0, list.FindIndex(version => version.Enabled));
    }

    /// <summary>
    /// Appendix B's question for Restore, which the picker (<see cref="PickerLabel"/>) goes in: for OPL's settings a
    /// question with Restore the default, as OPL's Save, for a menu (<paramref name="menu"/>) a warning with Cancel the
    /// default, as the menu's Save, as it is a file the PS2 starts with, which its risk line says ("The PS2 reads it when
    /// it starts, so choose a version you know works."); the body names <paramref name="paths"/>, the files that go back,
    /// by name and place ("conf_opl.cfg on memory card 1 goes back to the version you choose."), so it never reads as a
    /// restore of another file, says in one line what goes back with them ("Settings changed since then, here or on the
    /// TV, go back too."), says the current file (or files) is kept only for those <paramref name="snapshot"/> has there
    /// now, and ends with the card sentence when one goes to a memory card. Onto OPL's "None yet", where the version only
    /// makes files, it says where Loadout makes them: "Loadout makes conf_opl.cfg from the version you choose, in an OPL
    /// folder on memory card 1 with OPL's icon." For OPL's settings, <paramref name="turnsOff"/> (a version that turns USB
    /// games, Hard disk games or Apps Off, <see cref="OplTexts.RestoreOff"/>) asks in Save's warning style: a warning with
    /// Cancel the default and Save's risk line. With <paramref name="unsaved"/>, the page's unsaved changes, which a
    /// restore drops, it says so: "Your unsaved changes on this page are dropped too."
    /// </summary>
    public static SetupQuestion Question(IReadOnlyList<string> paths, SetupSnapshot snapshot, bool menu, bool turnsOff = false, int leftOut = 0, bool unsaved = false, bool riskApart = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (paths.Count == 0)
        {
            throw new ArgumentException("Restore puts back at least one file.", nameof(paths));
        }

        var names = paths.Select(LauncherConfigs.FileName).Distinct(StringComparer.Ordinal).ToList();
        var several = paths.Count > 1;
        var files = MenuTexts.Named(paths, "and");
        var current = paths.Count(path => snapshot.File(path).Content is not null);

        // The copies on this PC the picker leaves out (RestoreList.LeftOut), so a copy seen in the folder isn't looked for in vain.
        var left = leftOut switch
        {
            <= 0 => null,
            1 => "1 copy on this PC was changed, deleted or can't be opened since, so it isn't listed.",
            _ => leftOut.ToString(CultureInfo.InvariantCulture) + " copies on this PC were changed, deleted or can't be opened since, so they aren't listed.",
        };
        var dropped = unsaved ? "Your unsaved changes on this page are dropped too." : null;
        string?[] sentences = !menu && current == 0
            ?
            [
                "Loadout makes " + And(names) + " from the version you choose, " + MadeWhere(paths[0], snapshot) + ".",
                dropped,
                left,
                MenuTexts.CardSentence(paths),
            ]
            :
            [
                files + (several ? " go back" : " goes back") + " to the version you choose.",
                menu ? (several ? "The PS2 reads them" : "The PS2 reads it") + " when it starts, so choose a version you know works."
                    : turnsOff && !riskApart ? OplTexts.OffRisk
                    : null,
                menu ? "Items and settings changed since then, here or on the TV, go back too." : "Settings changed since then, here or on the TV, go back too.",
                dropped,
                current == 0 ? null
                    : (current > 1 ? "The current files are kept" : "The current file is kept") + " on the PS2 and on this PC, so you can switch back the same way.",
                left,
                MenuTexts.CardSentence(paths),
            ];
        return new SetupQuestion(
            menu ? "Restore previous menu" : "Restore previous settings",
            string.Join(" ", sentences.OfType<string>()),
            [],
            "_Restore",
            "Cancel",
            Warn: menu || turnsOff,
            CancelIsDefault: menu || turnsOff);
    }

    // Where a restore onto no file makes it: "in an OPL folder on memory card 1 with OPL's icon" where the card has no OPL
    // folder (SetupSaver makes it with OPL's icon), "in the OPL folder on memory card 1", else its place.
    private static string MadeWhere(string path, SetupSnapshot snapshot) => OplFiles.PlaceOf(path) switch
    {
        OplPlace.Card1 when !snapshot.Card1HasOplFolder => "in an OPL folder on memory card 1 with OPL's icon",
        OplPlace.Card2 when !snapshot.Card2HasOplFolder => "in an OPL folder on memory card 2 with OPL's icon",
        OplPlace.Card1 or OplPlace.Card2 => "in the OPL folder " + LauncherConfigs.Place(path),
        _ => OplFiles.Where(path),
    };

    // A version's date as the picker shows it: "27 Nov 2026, 10:42", this PC's time.
    private static string Day(DateTimeOffset when) => when.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    // A copy's date as its label and a restore's result say it: "27 Nov 2026 at 10:42", this PC's time.
    internal static string At(DateTimeOffset when) => when.ToLocalTime().ToString("d MMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture);

    // A version, disabled with its reason when it holds what the PS2 has now (it would change nothing), when Loadout can't
    // read one of its files safely, or when the refuse rule refuses it.
    private static RestoreVersion Version(string label, bool onPs2, Dictionary<string, byte[]?> files, SetupSnapshot snapshot, Func<byte[], bool> readable)
    {
        if (files.All(file => SameBytes(file.Value, snapshot.File(file.Key).Content)))
        {
            return new RestoreVersion(label + (files.Count > 1 ? SameAsTheFiles : SameAsTheFile), onPs2, files, Enabled: false) { SameAsNow = true };
        }

        if (!Readable(files, readable))
        {
            return new RestoreVersion(label + CantRead, onPs2, files, Enabled: false);
        }

        return BayWays.Refuses(snapshot, files)
            ? new RestoreVersion(label + NoWay, onPs2, files, Enabled: false)
            : new RestoreVersion(label, onPs2, files, Enabled: true);
    }

    /// <summary>Whether Restore can read a version of OPL's settings file safely: <see cref="OplConfigText.Parse"/> takes it.</summary>
    public static bool OplReadable(byte[] content) => OplConfigText.Parse(content) is not null;

    /// <summary>
    /// Whether Restore can read a version of <paramref name="menu"/>'s file safely: its launcher's strict parse takes it
    /// (<see cref="Ps2bblFile.Strict"/>, <see cref="MenuFile.Strict"/>); never for a menu of no known kind.
    /// </summary>
    public static Func<byte[], bool> MenuReadable(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return menu.IsButtons ? content => Ps2bblFile.Parse(content).Strict
            : menu.Family is { } family ? content => MenuFile.Parse(family, content).Strict
            : _ => false;
    }

    // True when every file of a version is there, not empty, and read safely: else the version is " · can't be read
    // safely", and the Restore dialog lists nothing it would change (RestorePreview).
    internal static bool Readable(IReadOnlyDictionary<string, byte[]?> files, Func<byte[], bool> readable) =>
        files.Values.All(content => content is { Length: > 0 } && readable(content));

    // A copy's bytes while they are still those recorded; null when it changed or can't be read since it was listed.
    internal static byte[]? Bytes(SetupCopy copy)
    {
        try
        {
            var content = File.ReadAllBytes(copy.File);
            return string.Equals(SetupSaver.Sha256(content), copy.Sha256, StringComparison.OrdinalIgnoreCase) ? content : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Why a backup couldn't be read, in plain words: its file by name, never its path, nor Loadout Bay's name for it.
    private static string Unreadable(string path, string message)
    {
        var plain = "Loadout Bay couldn't read the " + LauncherConfigs.FileName(path) + " kept on the PS2 from before your last save.";
        return message.Contains(".bak", StringComparison.OrdinalIgnoreCase) || message.Contains(path, StringComparison.OrdinalIgnoreCase)
            ? plain
            : plain + " " + message;
    }

    // Two versions that put back the same files with the same bytes.
    private static bool SameFiles(IReadOnlyDictionary<string, byte[]?> one, IReadOnlyDictionary<string, byte[]?> other) =>
        one.Count == other.Count && one.All(file => other.TryGetValue(file.Key, out var content) && SameBytes(file.Value, content));

    private static bool SameBytes(byte[]? one, byte[]? other) => one is null ? other is null : other is not null && one.AsSpan().SequenceEqual(other);

    private static string And(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
}
