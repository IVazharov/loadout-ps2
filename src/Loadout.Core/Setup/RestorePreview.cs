using System.Globalization;
using Loadout.Apps;

namespace Loadout.Setup;

/// <summary>What a line of the Restore dialog's list is: a change, or a heading over a file's changes ("In conf_opl.cfg:").</summary>
public enum PreviewKind
{
    Change,
    Heading,
}

/// <summary>
/// A line of the Restore dialog's list (<see cref="RestorePreview"/>), with the tooltip that names what it counts, or null;
/// its <see cref="Kind"/>, and the lines its "Show them" adds (<see cref="Details"/>: the keys the page doesn't show).
/// </summary>
public sealed record PreviewLine(string Text, string? Tip = null)
{
    public PreviewKind Kind { get; init; }

    public IReadOnlyList<string> Details { get; init; } = [];
}

/// <summary>
/// What a version Restore can bring back changes on the PS2 (the design's P8a, with the UX critique's changes): the list
/// the Restore dialog shows for everyone under "Restoring this version changes:", in Save's own words, from the file as
/// the PS2 has it now to the version's (now → after). It is made from bytes already read, the backups the versions' read
/// fetched and the copies' files on this PC: no Bay command, and the SMB password is never in it, only "Password:
/// changes".
/// </summary>
public static class RestorePreview
{
    /// <summary>The heading above the list, which gives the arrows their direction.</summary>
    public const string Heading = "Restoring this version changes:";

    /// <summary>The lines the list shows at once; it scrolls, so the dialog keeps its size as the picker changes.</summary>
    public const int ShownLines = 8;

    private const string Arrow = " → ";

    private const string Layout = "Only the file's comments, blank lines or layout change.";

    // A version SetupRestore lists as " · can't be read safely": a list from it would read it as empty or in part.
    private const string CantRead = "Loadout can't read this version safely, so it can't list what it changes.";

    /// <summary>
    /// The list for a version of OPL's settings (<paramref name="form"/>, the tab's, gives the labels and the numbering): per
    /// file, each setting the page shows that changes ("Network games (ETH Start Mode): Auto → Manual", "IP Address:
    /// 192.168.0.20 → 192.168.0.10", "Password: changes"), then once "And 3 settings this page doesn't show." (as the file's
    /// only line "Only 3 settings this page doesn't show change.") for the other keys that change, whose tooltip names them
    /// and whose <see cref="PreviewLine.Details"/> the list's "Show them" adds ("gui_theme: green → blue"; a key that holds a
    /// password only as "changes"); with the two files the question names, each file's lines under its heading as Save
    /// heads them ("In conf_network.cfg:"), and "conf_network.cfg doesn't change." for one that doesn't; a file there isn't
    /// now is "Makes conf_opl.cfg with:". A version the same as the file now: "This version is the same as the file now." A
    /// version with a file that is empty or that <see cref="OplConfigText.Parse"/> refuses, which Restore can't bring back,
    /// has no list, as it would read that file as empty: "Loadout can't read this version safely, so it can't list what it
    /// changes."
    /// </summary>
    public static IReadOnlyList<PreviewLine> Of(RestoreVersion version, SetupSnapshot snapshot, OplForm form)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(form);
        if (version.SameAsNow)
        {
            return [Same(version)];
        }

        if (!SetupRestore.Readable(version.Files, SetupRestore.OplReadable))
        {
            return [new PreviewLine(CantRead)];
        }

        // Each file the question names, in its order: its part, or null for one that doesn't change.
        var files = new List<(string Name, Part? Part)>();
        foreach (var (path, content) in version.Files)
        {
            var now = snapshot.File(path).Content;
            var name = LauncherConfigs.FileName(path);
            if (content is null || SameBytes(now, content))
            {
                files.Add((name, null));
                continue;
            }

            var was = now is null ? null : OplConfigText.Parse(now);
            var then = OplConfigText.Parse(content);
            var lines = new List<PreviewLine>();
            HashSet<string> shown;
            if (string.Equals(name, OplFiles.NetworkName, StringComparison.OrdinalIgnoreCase))
            {
                var (before, after) = (OplSettings.ReadNet(was), OplSettings.ReadNet(then));
                lines.AddRange(OplSettings.NetChanges(before, after).Select(change => new PreviewLine(OplTexts.NetChangeLine(change.Key, before, after))));
                shown = [.. OplSettings.AllNet(OplSettings.NetDefaults).Select(pair => pair.Key)];
            }
            else
            {
                var numbering = form.Builds.Numbering;
                var (before, after) = (OplSettings.Read(was, numbering), OplSettings.Read(then, numbering));
                lines.AddRange(OplSettings.Changes(before, after, numbering).Select(change => new PreviewLine(OplTexts.ChangeLine(form, change.Key, before, after))));
                shown = [.. OplSettings.All(before, numbering).Select(pair => pair.Key)];
            }

            // The keys the page doesn't show, counted; as the file's only line it says so whole (U3). "Show them" adds them.
            var hidden = Hidden(was, then, shown);
            if (hidden.Count > 0)
            {
                var count = hidden.Count.ToString(CultureInfo.InvariantCulture);
                var text = lines.Count == 0
                    ? "Only " + count + (hidden.Count == 1 ? " setting this page doesn't show changes." : " settings this page doesn't show change.")
                    : "And " + count + (hidden.Count == 1 ? " setting this page doesn't show." : " settings this page doesn't show.");
                lines.Add(new PreviewLine(text, string.Join("\n", hidden)) { Details = hidden });
            }

            files.Add((name, new Part(now is null ? "Makes " + name + " with:" : "In " + name + ":", now is null, lines.Count > 0 ? lines : [new PreviewLine(Layout)])));
        }

        // As Save heads them (F37), and by file whenever the question names two, the one that doesn't change said so (U10).
        if (files.TrueForAll(file => file.Part is null))
        {
            return [Same(version)];
        }

        if (files.Count == 1)
        {
            var part = files[0].Part!;
            return part.Made ? [Head(part.Head), .. part.Lines] : part.Lines;
        }

        return [.. files.SelectMany(file => file.Part is { } part ? part.Lines.Prepend(Head(part.Head)) : [new PreviewLine(file.Name + " doesn't change.")])];
    }

    /// <summary>
    /// The list for a version of <paramref name="menu"/> (the menu as read): per file, "Removed: Loadout test 27", "Added:
    /// Browser", "Renamed: wLE 2026 → wLaunchELF" (an item that starts the same, by its paths and arguments, under another
    /// name), "Starts another file: wLaunchELF" (an item of the same name that starts something else), "Starts with
    /// another argument: wLaunchELF" (one of the same name that starts the same files with another argument), "The order
    /// changes.", and "And 2 other lines of FREEHDB.CNF change." for the lines that aren't an item's; for PS2BBL, by
    /// button: "Added: ULE.ELF on R1", "Removed: wLaunchELF on R1", "L2: Loadout Bay → ULE.ELF". With two files that change
    /// alike, the lines once; that change apart, each file's under its name and place ("In FREEMCB.CNF on memory card 1:").
    /// A version the same as the files now: "This version is the same as the file now." A version with a file that is
    /// empty or that the strict parse refuses (<see cref="SetupRestore.MenuReadable"/>) has no list, as one would be partial:
    /// "Loadout can't read this version safely, so it can't list what it changes."
    /// </summary>
    public static IReadOnlyList<PreviewLine> Of(RestoreVersion version, SetupSnapshot snapshot, StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(menu);
        if (version.SameAsNow)
        {
            return [Same(version)];
        }

        if (!SetupRestore.Readable(version.Files, SetupRestore.MenuReadable(menu)))
        {
            return [new PreviewLine(CantRead)];
        }

        var parts = new List<Part>();
        var names = version.Files.Keys.Select(LauncherConfigs.FileName).ToList();
        foreach (var (path, content) in version.Files)
        {
            var now = snapshot.File(path).Content;
            if (content is null || SameBytes(now, content))
            {
                continue;
            }

            var name = LauncherConfigs.FileName(path);
            var lines = menu.IsButtons ? Buttons(now, content, snapshot, name)
                : menu.Family is { } family ? Items(family, now, content, name)
                : [];
            var head = now is null ? "Makes " + name + " with:"
                : names.Count(each => each.Equals(name, StringComparison.OrdinalIgnoreCase)) > 1 ? "In " + name + " " + LauncherConfigs.Place(path) + ":"
                : "In " + name + ":";
            parts.Add(new Part(head, now is null, lines.Count > 0 ? lines : [new PreviewLine(Layout)]));
        }

        return Joined(parts, version);
    }

    // A menu's items from the file now to the version's.
    private static List<PreviewLine> Items(MenuFamily family, byte[]? nowBytes, byte[] thenBytes, string name)
    {
        var now = nowBytes is null ? null : MenuFile.Parse(family, nowBytes);
        var then = MenuFile.Parse(family, thenBytes);
        var was = now?.Items ?? [];
        var after = then.Items;
        var osd = family == MenuFamily.OsdMenu;
        string Name(MenuItem item) => (osd && item.Name.StartsWith("$!", StringComparison.Ordinal) ? item.Name[2..] : item.Name).TrimEnd(' ', '\t');
        static bool SameStart(MenuItem one, MenuItem other) =>
            one.Paths.SequenceEqual(other.Paths, StringComparer.Ordinal) && one.Args.SequenceEqual(other.Args, StringComparer.Ordinal);

        // Matched as they are first (the same name starting the same, so a new separator or a second item that starts the
        // same isn't taken for a rename of one there), then by what they start (a rename), then by name (another file, or
        // the same files with another argument).
        var pairs = new List<(int Was, int After, bool ByName)>();
        var used = new HashSet<int>();
        foreach (var exact in new[] { true, false })
        {
            for (var at = 0; at < after.Count; at++)
            {
                if (pairs.Exists(pair => pair.After == at))
                {
                    continue;
                }

                var match = Enumerable.Range(0, was.Count)
                    .FirstOrDefault(index => !used.Contains(index) && SameStart(was[index], after[at]) && (!exact || Name(was[index]) == Name(after[at])), -1);
                if (match >= 0)
                {
                    used.Add(match);
                    pairs.Add((match, at, false));
                }
            }
        }

        for (var at = 0; at < after.Count; at++)
        {
            if (pairs.Exists(pair => pair.After == at))
            {
                continue;
            }

            var match = Enumerable.Range(0, was.Count).FirstOrDefault(index => !used.Contains(index) && Name(was[index]) == Name(after[at]), -1);
            if (match >= 0)
            {
                used.Add(match);
                pairs.Add((match, at, true));
            }
        }

        var lines = new List<PreviewLine>();
        lines.AddRange(Enumerable.Range(0, was.Count).Where(index => !used.Contains(index)).Select(index => new PreviewLine("Removed: " + Name(was[index]))));
        lines.AddRange(Enumerable.Range(0, after.Count).Where(index => !pairs.Exists(pair => pair.After == index)).Select(index => new PreviewLine("Added: " + Name(after[index]))));
        lines.AddRange(pairs.Where(pair => !pair.ByName && Name(was[pair.Was]) != Name(after[pair.After])).OrderBy(pair => pair.After)
            .Select(pair => new PreviewLine("Renamed: " + Name(was[pair.Was]) + Arrow + Name(after[pair.After]))));
        lines.AddRange(pairs.Where(pair => pair.ByName).OrderBy(pair => pair.After).Select(pair => new PreviewLine(
            (was[pair.Was].Paths.SequenceEqual(after[pair.After].Paths, StringComparer.Ordinal) ? "Starts with another argument: " : "Starts another file: ")
            + Name(after[pair.After]))));
        var order = pairs.OrderBy(pair => pair.After).Select(pair => pair.Was).ToList();
        if (order.Zip(order.Skip(1)).Any(step => step.First > step.Second))
        {
            lines.Add(new PreviewLine("The order changes."));
        }

        lines.AddRange(Others(now?.OtherLines(), then.OtherLines(), name));
        return lines;
    }

    // PS2BBL's buttons from the file now to the version's, in the tab's order of the buttons.
    private static List<PreviewLine> Buttons(byte[]? nowBytes, byte[] thenBytes, SetupSnapshot snapshot, string name)
    {
        var now = nowBytes is null ? null : Ps2bblFile.Parse(nowBytes);
        var then = Ps2bblFile.Parse(thenBytes);
        string What(ButtonEntry entry) => entry.Name ?? MenuTargets.Named(entry.Paths[0], entry.Args, snapshot).Name;
        static bool SameEntry(ButtonEntry one, ButtonEntry other) =>
            one.Name == other.Name && one.Paths.SequenceEqual(other.Paths, StringComparer.Ordinal) && one.Args.SequenceEqual(other.Args, StringComparer.Ordinal);

        var lines = new List<PreviewLine>();
        foreach (var key in Ps2bblFile.Buttons)
        {
            var was = now?.Entries.FirstOrDefault(entry => entry.Key == key);
            var after = then.Entries.FirstOrDefault(entry => entry.Key == key);
            var button = Ps2bblFile.ButtonName(key);
            if (was is null && after is not null)
            {
                lines.Add(new PreviewLine("Added: " + What(after) + " on " + button));
            }
            else if (was is not null && after is null)
            {
                lines.Add(new PreviewLine("Removed: " + What(was) + " on " + button));
            }
            else if (was is not null && after is not null && !SameEntry(was, after))
            {
                lines.Add(new PreviewLine(button + ": " + What(was) + Arrow + What(after)));
            }
        }

        lines.AddRange(Others(now?.OtherLines(), then.OtherLines(), name));
        return lines;
    }

    // "And 2 other lines of FREEHDB.CNF change." for the lines that aren't an item's or a button's: each key = value line
    // that only one side has (a changed one counts once), and the comment lines one side has more of.
    private static IEnumerable<PreviewLine> Others(FileLines? now, FileLines then, string name)
    {
        var was = (now?.Lines ?? []).Select(line => line.Key + "=" + line.Value.TrimEnd(' ', '\t')).ToList();
        var after = then.Lines.Select(line => line.Key + "=" + line.Value.TrimEnd(' ', '\t')).ToList();
        var onlyAfter = 0;
        foreach (var line in after)
        {
            if (!was.Remove(line))
            {
                onlyAfter++;
            }
        }

        var count = Math.Max(onlyAfter, was.Count) + Math.Abs((now?.Comments ?? 0) - then.Comments);
        if (count > 0)
        {
            yield return new PreviewLine(count == 1
                ? "And 1 other line of " + name + " changes."
                : "And " + count.ToString(CultureInfo.InvariantCulture) + " other lines of " + name + " change.");
        }
    }

    // The keys of OPL's file that the page doesn't show and that change, as the tooltip of "And 3 settings this page
    // doesn't show." names them: "gui_theme: green → blue", "not set" for a side without it; a password only as changing.
    private static List<string> Hidden(OplConfigText? was, OplConfigText? then, HashSet<string> shown)
    {
        var hidden = new List<string>();
        foreach (var key in (was?.Keys ?? []).Concat(then?.Keys ?? []).Distinct(StringComparer.Ordinal).Where(key => !shown.Contains(key)))
        {
            var (before, after) = (was?.Get(key), then?.Get(key));
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                hidden.Add(key.Contains("pass", StringComparison.OrdinalIgnoreCase)
                    ? key + ": changes"
                    : key + ": " + (before ?? "not set") + Arrow + (after ?? "not set"));
            }
        }

        return hidden;
    }

    // The parts as the list shows them: one part's lines alone, each part's under its heading when two change (or alike,
    // once), a file made always under "Makes … with:".
    private static List<PreviewLine> Joined(List<Part> parts, RestoreVersion version)
    {
        if (parts.Count == 0)
        {
            return [Same(version)];
        }

        if (parts.Count == 1 && !parts[0].Made)
        {
            return parts[0].Lines;
        }

        if (!parts.Exists(part => part.Made) && parts.Skip(1).All(part => part.Lines.Select(line => line.Text).SequenceEqual(parts[0].Lines.Select(line => line.Text), StringComparer.Ordinal)))
        {
            return parts[0].Lines;
        }

        return [.. parts.SelectMany(part => part.Lines.Prepend(Head(part.Head)))];
    }

    // A file's heading, as Save heads a file's changes: "In conf_opl.cfg:", "Makes conf_opl.cfg with:".
    private static PreviewLine Head(string text) => new(text) { Kind = PreviewKind.Heading };

    private static PreviewLine Same(RestoreVersion version) =>
        new(version.Files.Count > 1 ? "This version is the same as the files now." : "This version is the same as the file now.");

    private static bool SameBytes(byte[]? one, byte[] other) => one is not null && one.AsSpan().SequenceEqual(other);

    // A file's lines under its heading; Made for a file the PS2 doesn't have now.
    private sealed record Part(string Head, bool Made, List<PreviewLine> Lines);
}
