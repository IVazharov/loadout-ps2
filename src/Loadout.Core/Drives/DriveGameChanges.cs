using Loadout.Bay;
using Loadout.Core;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.Drives;

/// <summary>
/// What removing a game from a drive deletes: the game's file, or a split game's parts (and its entry in
/// <c>ul.cfg</c>), and what goes with it, relative to the drive's root.
/// </summary>
public sealed record DriveRemoval(DriveGame Game, IReadOnlyList<string> GameFiles, IReadOnlyList<string> Extras)
{
    public int FileCount => GameFiles.Count + Extras.Count;

    /// <summary>True for a split game whose parts are gone from the drive: only its entry in <c>ul.cfg</c> is left to go.</summary>
    public bool PartsGone { get; init; }

    /// <summary>For a split game that stays, as its parts can't be told for sure: why, for "X was not removed: …"; else null.</summary>
    public string? Stays { get; init; }
}

/// <summary>How a removal went: the games gone, what couldn't be deleted, and the files and bytes freed.</summary>
public sealed record DriveRemovalResult(IReadOnlyList<DriveGame> Removed, IReadOnlyList<string> Problems, int FilesDeleted, long BytesFreed);

/// <summary>
/// Changes to games on a drive, as Installed Games makes them for the PS2:
/// removing games, changing a game's title (its file's name, the way its loader lists it) and OPL's modes in its
/// settings file. A drive has no Recycle Bin: what is removed is deleted for good.
/// </summary>
public static class DriveGameChanges
{
    /// <summary>
    /// What removing <paramref name="games"/> deletes: each game's file or parts, its NHDDL settings file, and its artwork
    /// and OPL settings file unless another game on the drive (<paramref name="all"/>) has the same disc ID. Memory
    /// cards stay: their saves are hard to replace.
    /// </summary>
    public static IReadOnlyList<DriveRemoval> PlanRemove(string root, IReadOnlyList<DriveGame> games, IReadOnlyList<DriveGame> all)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(all);
        var leaving = games.ToHashSet();
        var staying = all.Where(game => !leaving.Contains(game)).Select(game => game.DiscId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<DriveRemoval>();
        foreach (var game in games)
        {
            DiscId? id = DiscId.TryParse(game.DiscId, out var parsed) ? parsed : null;
            var files = new List<string>();
            var gone = false;
            string? stays = null;
            if (game.IsUsbExtreme)
            {
                // Parts that may be there but can't be told for its own (another tool's name, or two sets for one startup): Remove
                // says so and keeps it listed.
                if (id is { } split)
                {
                    gone = UsbExtreme.PartsAreGone(root, game.Title, split);
                    stays = UsbExtreme.WhyNotTold(root, game.Title, split);
                    files.AddRange(UsbExtreme.FindParts(root, game.Title, split));
                }
            }
            else
            {
                files.Add(Path.Combine(game.Folder, game.FileName));
            }

            var extras = new List<string>();
            if (game.NhddlFileName is { } nhddl && File.Exists(Path.Combine(root, NhddlGameSettings.Folder, NhddlGameSettings.FileName(nhddl))))
            {
                extras.Add(Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName(nhddl)));
            }

            if (id is { } disc && !staying.Contains(game.DiscId) && shared.Add(game.DiscId))
            {
                var art = Path.Combine(root, "ART");
                if (Directory.Exists(art))
                {
                    extras.AddRange(Directory.EnumerateFiles(art)
                        .Select(Path.GetFileName)
                        .Where(name => name!.StartsWith(disc.OplFileStem + "_", StringComparison.OrdinalIgnoreCase))
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .Select(name => Path.Combine("ART", name!)));
                }

                // Its .part too, from a write cut short: the game put there again would get it for its settings.
                var settings = Path.Combine("CFG", OplGameSettings.FileName(disc));
                extras.AddRange(new[] { settings, settings + ".part" }.Where(file => File.Exists(Path.Combine(root, file))));
            }

            plan.Add(new DriveRemoval(game, files, extras) { PartsGone = gone && files.Count == 0, Stays = stays });
        }

        return plan;
    }

    /// <summary>
    /// Deletes what <see cref="PlanRemove"/> named. Split games leave <c>ul.cfg</c> first, so OPL never lists one with
    /// parts missing; one whose parts are gone for sure only leaves the list, one whose parts can't be told stays listed, and one none of whose parts could be deleted is listed
    /// again. A game whose file can't be deleted keeps its settings, and the artwork and OPL settings it shares with
    /// another copy of the same disc stay while any such copy stays. Failures are told; the rest goes on.
    /// </summary>
    public static DriveRemovalResult Remove(string root, IReadOnlyList<DriveRemoval> plan)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(plan);
        var removed = new List<DriveGame>();
        var problems = new List<string>();
        var deleted = 0;
        long freed = 0;
        var work = plan.ToList();
        foreach (var lost in work.Where(removal => removal.Game.IsUsbExtreme && removal.GameFiles.Count == 0 && !removal.PartsGone).ToList())
        {
            problems.Add(lost.Game.Title + " was not removed: " + (lost.Stays ?? "its disc ID can't be read") + ", so ul.cfg keeps it.");
            work.Remove(lost);
        }

        var splits = work.Where(removal => removal.Game.IsUsbExtreme).ToList();
        var entries = new Dictionary<DriveRemoval, byte[]>();
        if (splits.Count > 0)
        {
            try
            {
                var list = ReadList(root);
                foreach (var split in splits)
                {
                    var startup = DiscId.TryParse(split.Game.DiscId, out var id) ? id.OplFileStem : string.Empty;
                    if (list.FirstOrDefault(entry => entry.Game.Name == split.Game.Title && entry.Game.Startup == startup).Raw is { } raw)
                    {
                        entries[split] = raw;
                    }
                }

                WriteList(root, list.Where(entry => !entries.ContainsValue(entry.Raw)).Select(entry => entry.Raw));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add("ul.cfg could not be changed, so " + string.Join(", ", splits.Select(removal => removal.Game.Title)) + " stayed: " + ex.Message.TrimEnd());
                work.RemoveAll(splits.Contains);
                entries.Clear();
            }
        }

        // The games' files first; then, for each game gone whole, what goes with it.
        var whole = new List<DriveRemoval>();
        var relist = new List<byte[]>();
        foreach (var removal in work)
        {
            var gone = 0;
            foreach (var file in removal.GameFiles)
            {
                if (Delete(root, file, problems))
                {
                    gone++;
                }
            }

            deleted += gone;
            if (gone == removal.GameFiles.Count)
            {
                whole.Add(removal);
            }
            else if (gone == 0 && entries.TryGetValue(removal, out var raw))
            {
                relist.Add(raw);
            }
        }

        if (relist.Count > 0)
        {
            try
            {
                WriteList(root, ReadList(root).Select(entry => entry.Raw).Concat(relist));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add("ul.cfg could not list again the split games whose parts stayed: " + ex.Message.TrimEnd());
            }
        }

        var kept = work.Except(whole).Select(removal => removal.Game.DiscId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var removal in whole)
        {
            removed.Add(removal.Game);
            freed += removal.Game.Bytes;
            foreach (var extra in removal.Extras)
            {
                var shared = extra.StartsWith("ART" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || extra.StartsWith("CFG" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                if (shared && kept.Contains(removal.Game.DiscId))
                {
                    continue;
                }

                if (Delete(root, extra, problems))
                {
                    deleted++;
                }
            }
        }

        return new DriveRemovalResult(removed, problems, deleted, freed);
    }

    /// <summary>
    /// The game's file name for a new title, in the form it has now: OPL's (<c>SLUS_208.18.Title.iso</c> or
    /// <c>.zso</c>) or a plain title (<c>Title.iso</c>) for NHDDL; for a split game, the name OPL lists in
    /// <c>ul.cfg</c> (printable ASCII, 32 characters at most). Empty when the title gives no name.
    /// </summary>
    public static string NameFor(DriveGame game, string title)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(title);
        if (game.IsUsbExtreme)
        {
            return UsbExtreme.Name(title);
        }

        var extension = Path.GetExtension(game.FileName);
        if (game.NamedWithId && DiscId.TryParse(game.DiscId, out var id))
        {
            var part = DriveGameNames.Safe(title, DriveGameNames.TitleMax);
            return part.Length == 0 ? string.Empty : id.OplFileStem + "." + part + extension;
        }

        var plain = DriveGameNames.Safe(title, DriveGameNames.TitleMax);
        return plain.Length == 0 ? string.Empty : plain + extension;
    }

    /// <summary>
    /// Gives a game a new title: renames its file (and its NHDDL settings file) or a split game's parts and its
    /// <c>ul.cfg</c> entry. A name another file has, or one that can't be made, is refused and nothing changes.
    /// </summary>
    public static DriveRenameResult Retitle(string root, DriveGame game, string title)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(game);
        var name = NameFor(game, title ?? string.Empty);
        if (name.Length == 0)
        {
            return new DriveRenameResult([], [game.Title + " kept its name: the title has nothing a file name can hold."]);
        }

        return game.IsUsbExtreme ? RetitleSplit(root, game, name) : RetitleFile(root, game, name);
    }

    /// <summary>OPL's compatibility modes for a game, from its settings file on the drive (0 when it has none).</summary>
    public static byte ModesOf(string root, DiscId discId)
    {
        ArgumentNullException.ThrowIfNull(root);
        var path = Path.Combine(root, "CFG", OplGameSettings.FileName(discId));
        return File.Exists(path) ? OplGameSettings.Parse(File.ReadAllBytes(path)).CompatibilityModes : (byte)0;
    }

    /// <summary>OPL's settings of these games by disc ID, as their files on the drive have them; null for one whose file can't be read.</summary>
    public static IReadOnlyDictionary<string, OplModes?> SettingsOf(string root, IEnumerable<DriveGame> games)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(games);
        var settings = new Dictionary<string, OplModes?>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in games)
        {
            if (!settings.ContainsKey(game.DiscId) && DiscId.TryParse(game.DiscId, out var id))
            {
                try
                {
                    settings[game.DiscId] = OplModes.Of(ReadSettings(Path.Combine(root, "CFG", OplGameSettings.FileName(id))));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    settings[game.DiscId] = null;
                }
            }
        }

        return settings;
    }

    /// <summary>Sets OPL's compatibility modes in the game's settings file on the drive, every other line kept.</summary>
    public static void SetModes(string root, DiscId discId, byte modes) => ChangeSettings(root, discId, new SettingsChange(0xFF, modes, null));

    /// <summary>
    /// Changes the modes of several games, in each game's own settings file, and in it only what <paramref name="change"/> touches; nothing is
    /// written where the file says so already. A game whose file can't be read or written stays as it is and doesn't stop the others; a drive that
    /// is gone does, and doing the whole of it again does no harm. Two games of one disc have one file. <paramref name="progress"/> gets how many
    /// games are over.
    /// </summary>
    public static SettingsChanged<DriveGame> ChangeModes(string root, IReadOnlyList<DriveGame> games, SettingsChange change, IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(change);
        var done = new List<(DriveGame, OplModes)>();
        var failed = new List<(DriveGame, string)>();
        foreach (var file in games.GroupBy(game => DiscId.TryParse(game.DiscId, out var id) ? id : throw new ArgumentException(game.Title + " has no disc ID.", nameof(games))).ToList())
        {
            try
            {
                var now = OplModes.Of(ChangeSettings(root, file.Key, change));
                done.AddRange(file.Select(game => (game, now)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!Directory.Exists(root))
                {
                    return new SettingsChanged<DriveGame>(done, failed, ex);
                }

                failed.AddRange(file.Select(game => (game, ex.Message.TrimEnd())));
            }

            progress?.Report(done.Count + failed.Count);
        }

        return new SettingsChanged<DriveGame>(done, failed, null);
    }

    /// <summary>
    /// A game's settings file as the drive holds it now, before a change of it; <see cref="OplGameSettings.Empty"/> where it has none, never where it
    /// can't be read, which throws: taken for none, it would be made anew without its other lines. Settings that are there only as the <c>.part</c>
    /// of a write get their name back first, as the next write would go over their only copy: a drive taken out while Windows puts the new file in
    /// the old one's place may keep just that.
    /// </summary>
    internal static OplGameSettings SettingsToChange(string path)
    {
        var part = path + ".part";
        if (!File.Exists(path) && File.Exists(part) && File.ReadAllBytes(part) is [.., (byte)'\n'])
        {
            File.Move(part, path);
        }

        return ReadSettings(path);
    }

    private static OplGameSettings ReadSettings(string path)
    {
        try
        {
            return OplGameSettings.Parse(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return OplGameSettings.Empty;
        }
    }

    private static OplGameSettings ChangeSettings(string root, DiscId discId, SettingsChange change)
    {
        ArgumentNullException.ThrowIfNull(root);
        var path = Path.Combine(root, "CFG", OplGameSettings.FileName(discId));
        var settings = SettingsToChange(path);
        if (!Directory.Exists(root))
        {
            // Asked after the read, which takes a file on a drive that is gone for one that was never there.
            throw new DirectoryNotFoundException(root + " can't be reached any more.");
        }

        var content = settings.With(change);
        var changed = OplGameSettings.Parse(content);
        if (OplModes.Of(changed) == OplModes.Of(settings))
        {
            return settings;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        DriveFileWriter.WriteAll(path + ".part", content);
        PutInPlace.Move(path + ".part", path);
        return changed;
    }

    private static DriveRenameResult RetitleFile(string root, DriveGame game, string name)
    {
        var from = Path.Combine(game.Folder, game.FileName);
        var to = Path.Combine(game.Folder, name);
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return new DriveRenameResult([], []);
        }

        if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, to)))
        {
            return new DriveRenameResult([], [game.Title + " kept its name: " + to + " is already on the drive."]);
        }

        string? settingsFrom = null;
        string? settingsTo = null;
        if (game.NhddlFileName is { } nhddl)
        {
            var oldSettings = Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName(nhddl));
            var newSettings = Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName(name));
            if (File.Exists(Path.Combine(root, oldSettings)) && (!File.Exists(Path.Combine(root, newSettings)) || string.Equals(oldSettings, newSettings, StringComparison.OrdinalIgnoreCase)))
            {
                settingsFrom = oldSettings;
                settingsTo = newSettings;
            }
        }

        return DriveGameRenamer.Apply(root, [new DriveRename(from, to, settingsFrom, settingsTo)]);
    }

    // The parts take the new name's checksum; ul.cfg's entry takes the name only once every part has it, and a part that
    // can't be renamed puts the others back.
    private static DriveRenameResult RetitleSplit(string root, DriveGame game, string name)
    {
        if (!DiscId.TryParse(game.DiscId, out var id))
        {
            return new DriveRenameResult([], [game.Title + " kept its name: its disc ID can't be read."]);
        }

        if (name == game.Title)
        {
            return new DriveRenameResult([], []);
        }

        var list = ReadList(root);
        var index = list.FindIndex(entry => entry.Game.Name == game.Title && entry.Game.Startup == id.OplFileStem);
        if (index < 0)
        {
            return new DriveRenameResult([], [game.Title + " kept its name: ul.cfg no longer lists it."]);
        }

        if (list.Any(entry => entry.Game.Name == name && entry.Game.Startup == id.OplFileStem))
        {
            return new DriveRenameResult([], [game.Title + " kept its name: ul.cfg already lists " + name + "."]);
        }

        // The parts as they are named on the drive (another tool's name may checksum differently here), each keeping its number.
        var found = UsbExtreme.FindParts(root, game.Title, id);
        if (list[index].Game.Parts == 0 || found.Count == 0)
        {
            return new DriveRenameResult([], [game.Title + " kept its name: " + (UsbExtreme.WhyNotTold(root, game.Title, id) ?? "its parts were not found at the drive's root") + "."]);
        }

        var moves = found.Select(part => (From: part, To: UsbExtreme.PartFile(name, id, Convert.ToInt32(part[^2..], 16)))).ToList();
        if (moves.Any(move => !string.Equals(move.From, move.To, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, move.To))))
        {
            return new DriveRenameResult([], [game.Title + " kept its name: parts named for " + name + " are already on the drive."]);
        }

        var done = new List<(string From, string To)>();
        try
        {
            foreach (var move in moves)
            {
                File.Move(Path.Combine(root, move.From), Path.Combine(root, move.To));
                done.Add(move);
            }

            var entries = list.Select(entry => entry.Raw).ToList();
            entries[index] = Renamed(list[index].Raw, name);
            WriteList(root, entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var stuck = new List<string>();
            foreach (var move in Enumerable.Reverse(done))
            {
                try
                {
                    File.Move(Path.Combine(root, move.To), Path.Combine(root, move.From));
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    stuck.Add(move.To + " (was " + move.From + ")");
                }
            }

            return new DriveRenameResult([], [stuck.Count == 0
                ? game.Title + " kept its name: " + ex.Message.TrimEnd()
                : game.Title + " was not renamed (" + ex.Message.TrimEnd() + "), and these parts could not get their old names back, so OPL can't start it until they have them: "
                    + string.Join(", ", stuck) + "."]);
        }

        return new DriveRenameResult([new DriveRename(moves[0].From, moves[0].To)], []);
    }

    private static byte[] Renamed(byte[] entry, string name)
    {
        var renamed = (byte[])entry.Clone();
        Array.Clear(renamed, 0, UsbExtreme.NameMax);
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(renamed, 0);
        return renamed;
    }

    private static bool Delete(string root, string file, List<string> problems)
    {
        try
        {
            File.Delete(Path.Combine(root, file));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add(file + " could not be deleted: " + ex.Message.TrimEnd());
            return false;
        }
    }

    private static List<(UsbExtreme.Game Game, byte[] Raw)> ReadList(string root)
    {
        var path = Path.Combine(root, UsbExtreme.ListName);
        if (!File.Exists(path))
        {
            return [];
        }

        var bytes = File.ReadAllBytes(path);
        return [.. UsbExtreme.Read(bytes).Select((game, at) => (game, bytes.AsSpan(at * UsbExtreme.EntryBytes, UsbExtreme.EntryBytes).ToArray()))];
    }

    // ul.cfg written whole as .part, then in place of the old one; with no entries left, the file goes.
    private static void WriteList(string root, IEnumerable<byte[]> entries)
    {
        var path = Path.Combine(root, UsbExtreme.ListName);
        var bytes = entries.SelectMany(entry => entry).ToArray();
        if (bytes.Length == 0)
        {
            File.Delete(path);
            return;
        }

        DriveFileWriter.WriteAll(path + ".part", bytes);
        PutInPlace.Move(path + ".part", path);
    }
}
