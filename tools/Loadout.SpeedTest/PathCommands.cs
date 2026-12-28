using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Loadout.Bay;

namespace Loadout.SpeedTest;

/// <summary>
/// The console commands: the console's setup, files by path through Loadout Bay's guard, an app put into OPL's Apps, and
/// the memory card slots, so console tests need no steps on the TV.
/// </summary>
public static class PathCommands
{
    /// <summary>
    /// Runs <c>console</c>, <c>path ...</c>, <c>place space ...</c>, <c>part ...</c>, <c>opl ...</c>, <c>app install ...</c> or <c>card ...</c> (<paramref name="args"/> starts with the command)
    /// against the Loadout Bay at <paramref name="host"/>: 0 when it worked, 1 when it failed, 2 for wrong arguments.
    /// </summary>
    public static async Task<int> RunAsync(string host, string[] args)
    {
        var confirmed = args.Contains("--confirmed");
        var rest = args.Where(arg => arg != "--confirmed").ToArray();
        try
        {
            return rest switch
            {
                ["console"] => await ConsoleAsync(host),
                ["path", "list", var folder] => await ListAsync(host, folder),
                ["path", "class", var path] => await ClassAsync(host, path),
                ["path", "tree", var path] => await TreeAsync(host, path),
                ["path", "browse", var folder] => await BrowseAsync(host, folder),
                ["path", "classes", var folder, .. var relatives] when relatives.Length > 0 => await ClassesAsync(host, folder, relatives),
                ["path", "get", var path, var file] => await GetAsync(host, path, file),
                ["path", "put", var file, var path, .. var options] => await PutAsync(host, file, path, confirmed, options),
                ["path", "setinfo", var path, .. var options] => await SetInfoAsync(host, path, confirmed, options),
                ["path", "rm", var path] => await ChangeAsync(host, client => DeleteAsync(client, path, confirmed), "Deleted " + path + "."),
                ["path", "mkdir", var path] => await ChangeAsync(host, client => client.MakeFolderAsync(path, confirmed), "Made the folder " + path + "."),
                ["path", "mv", var from, var to] => await ChangeAsync(host, client => RenameAsync(client, from, to, confirmed), "Renamed " + from + " to " + to + "."),
                ["place", "space", var root] => await PlaceSpaceAsync(host, root),
                ["place", "space", var root, "--watch", var seconds] when int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var watch)
                    && watch > 0 => await PlaceWatchAsync(host, root, watch),
                ["part", "list"] => await PartListAsync(host),
                ["part", "check"] when !confirmed => await PartRepairAsync(host, confirmed: false),
                ["part", "repair"] => await PartRepairAsync(host, confirmed),
                ["part", "make", var name, var size] when int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var megabytes) && megabytes > 0 =>
                    await ChangeAsync(host, client => client.MakePartitionAsync(name, megabytes, confirmed), "Made the partition " + name + "."),
                ["part", "remove", var name] => await ChangeAsync(
                    host, client => client.RemovePartitionAsync(PartitionName(name), confirmed), "Removed the partition " + name + "."),
                ["opl", "status"] => await OplStatusAsync(host),
                ["opl", "move", var size, var name] when int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var megabytes) && megabytes > 0 =>
                    await OplChangeAsync(host, megabytes, name, confirmed),
                ["opl", "switch", var name] => await OplChangeAsync(host, null, name, confirmed),
                ["opl", "cancel"] => await OplCancelAsync(host, 0, ""),
                ["opl", "settle", var id] => await OplCancelAsync(host, 1, id),
                ["app", "install", var elf, .. var options] => await InstallAppAsync(host, elf, confirmed, options),
                ["card", "info"] => await CardInfoAsync(host, null),
                ["card", "info", "--watch", var seconds] when int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var watch)
                    && watch > 0 => await CardInfoAsync(host, watch),
                ["card", "format", var slot] when slot is "1" or "2" => await ChangeAsync(
                    host, client => client.FormatCardAsync(slot == "1" ? 0 : 1, confirmed), "Formatted memory card " + slot + "."),
                _ => 2,
            };
        }
        catch (BayGuardException ex)
        {
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Refused ({ex.Class}, status {ex.Status}): {ex.Reason}"));
            return 1;
        }
        catch (LoadoutBayException ex)
        {
            Console.Error.WriteLine(ex.Status == 0 ? ex.Message : string.Create(CultureInfo.InvariantCulture, $"{ex.Message} (status {ex.Status})"));
            return 1;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// A partition's name as <c>part remove</c> takes it: as <c>part list</c> prints it, with other bytes as %XX; without a %
    /// it goes as it is, so a test can send a name Loadout Bay must refuse (a space first, a comma).
    /// </summary>
    public static string PartitionName(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return typed.Contains('%', StringComparison.Ordinal) ? BayWire.UnescapeName(typed) : typed;
    }

    // The setup in CONSOLE_INFO's own key=value form.
    private static async Task<int> ConsoleAsync(string host)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var info = await bay.GetConsoleInfoAsync();
        Console.WriteLine("romver=" + info.RomVersion);
        Console.WriteLine("hdd_boot=" + (info.HardDiskBoot switch { true => "1", false => "0", null => "unknown" }));
        Console.WriteLine("opl_partition=" + info.OplPartition);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"opl_free={info.OplFreeBytes} ({info.OplFreeBytes / (1024.0 * 1024.0):0.0} MiB)"));
        Console.WriteLine("apa_jail=" + (info.ApaJail ? "1" : "0"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"apa_limit={info.Limit?.Sectors ?? 0}"));
        Console.WriteLine("apa_past_limit=" + (info.Limit?.PartitionsPast == true ? "1" : "0"));
        Console.WriteLine("config_unparsed=" + (info.ConfigUnparsed ? "1" : "0"));
        Console.WriteLine("bay=" + info.BayPath);
        // Loadout keeps only the ID's hash, never the ID: it only says whether Loadout Bay gave one.
        Console.WriteLine("console_id=" + (info.ConsoleKey is null ? string.Empty : "(given)"));
        Console.WriteLine("bay_started=" + info.BayStarted);
        Console.WriteLine(info.IopFree is { } iop
            ? string.Create(CultureInfo.InvariantCulture, $"iop_free={iop} ({iop / 1024.0:0.0} KiB)")
            : "iop_free=");
        foreach (var launcher in info.Launchers)
        {
            Console.WriteLine("launcher=" + launcher.Kind + "|" + launcher.ConfigPath);
        }

        foreach (var launch in info.LaunchPaths)
        {
            Console.WriteLine("launch=" + launch);
        }

        foreach (var pair in info.LaunchBy)
        {
            Console.WriteLine("launch_by=" + pair.ConfigPath + "|" + pair.TargetPath);
        }

        foreach (var marker in info.Markers)
        {
            Console.WriteLine("marker=" + marker);
        }

        // OPL's partition and its setting, and a change the hard disk still holds, their lines as Loadout Bay gives them (since 0.12.0-dev.353).
        var text = Encoding.UTF8.GetString(await OplExchangeAsync(bay, BayWire.CommandConsoleInfo, []));
        foreach (var line in text.Split('\n').Where(line => line.StartsWith("opl_move=", StringComparison.Ordinal)
            || line.StartsWith("opl_setting=", StringComparison.Ordinal) || line.StartsWith("apa_held=", StringComparison.Ordinal)
            || line.StartsWith("opl_whole=", StringComparison.Ordinal) || line.StartsWith("opl_left=", StringComparison.Ordinal)
            || line.StartsWith("opl_at=", StringComparison.Ordinal) || line.StartsWith("bay_start=", StringComparison.Ordinal)))
        {
            Console.WriteLine(line);
        }

        return 0;
    }

    private static async Task<int> ListAsync(string host, string folder)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        return await ListAsync(bay, folder, Console.Out);
    }

    /// <summary><c>path list</c> over <paramref name="bay"/>, printed to <paramref name="to"/>: every entry of the folder, whatever its name.</summary>
    public static async Task<int> ListAsync(LoadoutBayClient bay, string folder, TextWriter to)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(to);
        var entries = await bay.ListPathAsync(folder, allNames: true);
        foreach (var entry in entries)
        {
            to.WriteLine(ListLine(folder, entry));
        }

        to.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{entries.Count} entries; the PC's clock says {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC."));
        return 0;
    }

    /// <summary>
    /// An entry of a folder as <c>path list</c> prints it: its name as a path carries it (<see cref="BayPathEntry.Wire"/>), which
    /// the other commands take as it stands, then its size, time and mode. A name a path must escape is said as it is too, when
    /// it can be shown, and one that no path can carry there (<see cref="BayWire.IsPath"/>) as one no command takes.
    /// </summary>
    public static string ListLine(string folder, BayPathEntry entry)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(entry);
        var modified = entry.Modified is { } time ? time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC" : "no time";
        var mode = entry.Mode != 0 ? string.Create(CultureInfo.InvariantCulture, $" | mode 0x{entry.Mode:X4}") : string.Empty;
        var line = entry.IsFolder
            ? $"  {entry.Wire}/ | folder | {modified}{mode}"
            : string.Create(CultureInfo.InvariantCulture, $"  {entry.Wire} | {entry.Size} bytes | {modified}{mode}");
        List<string> about = [];
        if (entry.Wire != entry.Name && !entry.Name.Any(char.IsControl))
        {
            about.Add("its name is " + BayWire.NameText(entry.Name));
        }

        if (!BayWire.IsPath((folder.EndsWith('/') ? folder : folder + "/") + entry.Wire))
        {
            about.Add("no path can carry it, so no command takes it");
        }

        return about.Count == 0 ? line : line + " | " + string.Join("; ", about);
    }

    private static async Task<int> ClassAsync(string host, string path)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var (pathClass, reason) = await bay.ClassifyPathAsync(path);
        Console.WriteLine(reason.Length > 0 ? pathClass + ": " + reason : pathClass + ".");
        return 0;
    }

    // A folder as the Files tab shows it (PATH_BROWSE): each entry with the class a change to it gets, and what a new file or
    // folder there would get.
    private static async Task<int> BrowseAsync(string host, string folder)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var clock = Stopwatch.StartNew();
        var browse = await bay.BrowseAsync(folder);
        foreach (var entry in browse.Entries)
        {
            var size = entry.IsFolder ? "folder" : string.Create(CultureInfo.InvariantCulture, $"{entry.Size} bytes");
            var modified = entry.Modified is { } time ? time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC" : "no time";
            var mode = entry.Mode != 0 ? string.Create(CultureInfo.InvariantCulture, $" | mode 0x{entry.Mode:X4}") : string.Empty;
            var kept = entry.KeptAsBak ? " (a delete keeps it as .bak)" : string.Empty;
            Console.WriteLine($"  {entry.Wire}{(entry.IsFolder ? "/" : string.Empty)} | {size} | {modified}{mode} | {Verdict(entry.Verdict)}{kept}");
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{browse.Entries.Count} entries, {browse.LeftOut} names left out; read in {clock.Elapsed.TotalSeconds:0.00} s."));
        Console.WriteLine("A new file here: " + Verdict(browse.NewFile));
        Console.WriteLine("A new folder here: " + Verdict(browse.NewFolder));
        if (browse.Stick is { } stick)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"The USB stick: {stick.Clusters} clusters of {stick.ClusterBytes} bytes, serial {Serial(stick.Serial)}."));
        }

        return 0;
    }

    private static async Task<int> PlaceSpaceAsync(string host, string root)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        return await PlaceSpaceAsync(bay, root, Console.Out);
    }

    /// <summary><c>place space</c> over <paramref name="bay"/>, printed to <paramref name="to"/>: the place's room and how long its answer took.</summary>
    public static async Task<int> PlaceSpaceAsync(LoadoutBayClient bay, string root, TextWriter to)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(to);
        var clock = Stopwatch.StartNew();
        var room = await bay.GetPlaceSpaceAsync(root);
        to.WriteLine(PlaceLine(root, room, clock.Elapsed));
        return 0;
    }

    private static async Task<int> PlaceWatchAsync(string host, string root, int seconds)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        return await PlaceWatchAsync(bay, root, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(2), Console.Out);
    }

    /// <summary>
    /// <c>place space &lt;root&gt; --watch &lt;seconds&gt;</c> over one connection, printed to <paramref name="to"/>: the setup found
    /// first (CONSOLE_INFO, which takes the USB stick's first look), the place's room, then again every
    /// <paramref name="interval"/> for <paramref name="duration"/>, printed when it changes, so the stick can be swapped or
    /// taken out meanwhile; then, when the stick's serial changed, or a stick came where there was none, a try at making the
    /// folder <c>LOADOUT-SWAP-CHECK</c> at its root, which Loadout Bay must refuse (<see cref="BayStickSwappedException"/>). 0,
    /// or 1 when the folder was made.
    /// </summary>
    public static async Task<int> PlaceWatchAsync(LoadoutBayClient bay, string root, TimeSpan duration, TimeSpan interval, TextWriter to)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(to);
        await bay.GetConsoleInfoAsync();
        var first = await PlaceOrWhyAsync(bay, root, to, null);
        var last = first;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration)
        {
            await Task.Delay(interval);
            last = await PlaceOrWhyAsync(bay, root, to, (clock.Elapsed, last));
        }

        if (!root.StartsWith("mass", StringComparison.OrdinalIgnoreCase) || last.Room is null
            || (first.Room is not null && first.Room.Serial == last.Room.Serial))
        {
            return 0;
        }

        var folder = root.TrimEnd('/') + "/LOADOUT-SWAP-CHECK";
        try
        {
            await bay.MakeFolderAsync(folder, confirmed: true);
            await bay.DeletePathAsync(folder, confirmed: true);
            to.WriteLine("Loadout Bay made " + folder + " on a stick swapped since the connection began, and was asked to delete it again.");
            return 1;
        }
        catch (BayStickSwappedException ex)
        {
            to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Making {folder} was refused: {ex.Message} (status {ex.Status})"));
            return 0;
        }
    }

    // The place's room, printed when it differs from the last (with the time since the watch began), or why it can't be read.
    private static async Task<(BayPlaceSpace? Room, string Why)> PlaceOrWhyAsync(
        LoadoutBayClient bay, string root, TextWriter to, (TimeSpan After, (BayPlaceSpace? Room, string Why) Last)? before)
    {
        var clock = Stopwatch.StartNew();
        (BayPlaceSpace? Room, string Why) now;
        try
        {
            now = (await bay.GetPlaceSpaceAsync(root), string.Empty);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            now = (null, string.Create(CultureInfo.InvariantCulture, $"{root}: {ex.Message} (status {ex.Status})"));
        }

        if (before is { } previous && previous.Last.Room == now.Room && previous.Last.Why == now.Why)
        {
            return now;
        }

        var after = before is { } since ? string.Create(CultureInfo.InvariantCulture, $"After {since.After.TotalSeconds:0} s: ") : string.Empty;
        to.WriteLine(after + (now.Room is { } room ? PlaceLine(root, room, clock.Elapsed) : now.Why));
        return now;
    }

    /// <summary>
    /// A place's room as <c>place space</c> prints it: its total (when known) and free bytes, with GiB, the unit room is
    /// counted in, whether it opens, the USB stick's serial as Windows' <c>vol</c> shows it, and the seconds the answer took.
    /// </summary>
    public static string PlaceLine(string root, BayPlaceSpace room, TimeSpan took)
    {
        ArgumentNullException.ThrowIfNull(room);
        var total = room.Total == 0 ? "total not known" : string.Create(CultureInfo.InvariantCulture, $"{room.Total} bytes in all ({Gib(room.Total)} GiB)");
        var opens = room.Opens
            ? string.Create(CultureInfo.InvariantCulture, $"{room.Free} free ({Gib(room.Free)} GiB), counted in units of {room.Unit} bytes")
            : "can't be opened: not prepared for files";
        var serial = room.Serial != 0 ? "; serial " + Serial(room.Serial) : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{root}: {total}, {opens}{serial}; answered in {took.TotalSeconds:0.00} s.");
    }

    private static string Gib(long bytes) => (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture);

    // A volume serial as Windows' vol prints it: 5A3C-1E07.
    private static string Serial(uint serial) =>
        string.Create(CultureInfo.InvariantCulture, $"{serial >> 16:X4}-{serial & 0xFFFF:X4}");

    private static async Task<int> PartListAsync(string host)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        return await PartListAsync(bay, Console.Out);
    }

    /// <summary>
    /// <c>part list</c> over <paramref name="bay"/>, printed to <paramref name="to"/>: the hard disk's size, what no partition
    /// holds beside FREE_SPACE's figure (the same without a limit), the limit, the sizes that fit, the games, and each other
    /// partition, its name in the wire form.
    /// </summary>
    public static async Task<int> PartListAsync(LoadoutBayClient bay, TextWriter to)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(to);
        var clock = Stopwatch.StartNew();
        var disk = await bay.ListPartitionsAsync();
        var took = clock.Elapsed;
        var space = await bay.GetFreeSpaceAsync();
        to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Hard disk: {disk.DiskBytes} bytes ({Gib(disk.DiskBytes)} GiB); listed in {took.TotalSeconds:0.00} s."));
        to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Free: {disk.FreeBytes} bytes ({Gib(disk.FreeBytes)} GiB) in no partition; FREE_SPACE says {space.FreeBytes} ({Gib((long)space.FreeBytes)} GiB)."));
        to.WriteLine(disk.LimitBytes == 0
            ? "New partitions may end anywhere on the disk."
            : string.Create(CultureInfo.InvariantCulture, $"New partitions must end within {disk.LimitBytes} bytes ({Gib(disk.LimitBytes)} GiB)."));
        if (disk.ApaJail)
        {
            to.WriteLine("APA-Jail: the disk is shared with a PC's partitions.");
        }

        to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Fits in one piece now, in MB: {(disk.FitsMegabytes.Count == 0 ? "none" : string.Join(", ", disk.FitsMegabytes))}; the largest piece is {disk.MaxPieceMegabytes} MB."));
        to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{disk.Games} games, {disk.Partitions.Count} other partitions:"));
        foreach (var partition in disk.Partitions)
        {
            to.WriteLine(PartitionLine(partition));
        }

        return 0;
    }

    private static async Task<int> PartRepairAsync(string host, bool confirmed)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        return await PartRepairAsync(bay, confirmed, Console.Out);
    }

    /// <summary>
    /// <c>part check</c>, and <c>part repair</c> with the yes when <paramref name="confirmed"/>, over <paramref name="bay"/>,
    /// printed to <paramref name="to"/>: what the hard disk's list is, whether it was repaired now, its games and partitions,
    /// and what is wrong. 0 for a whole list, else 1.
    /// </summary>
    public static async Task<int> PartRepairAsync(LoadoutBayClient bay, bool confirmed, TextWriter to)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(to);
        var clock = Stopwatch.StartNew();
        var check = await (confirmed ? bay.RepairPartitionsAsync(confirmed) : bay.CheckPartitionsAsync());
        var state = check.State switch
        {
            BayPartitionListState.Whole => check.Repaired ? "whole, repaired now" : "whole",
            BayPartitionListState.Repairable => "repairable (part repair --confirmed)",
            _ => "broken, and Loadout Bay doesn't repair it",
        };
        to.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"The hard disk's list is {state}: {check.Games} games, {check.Partitions} other partitions; answered in {clock.Elapsed.TotalSeconds:0.00} s."));
        var kind = check.Kind switch
        {
            BayPartitionRepairKind.End => "the last entry didn't end the list",
            BayPartitionRepairKind.Last => "the last entry isn't there",
            BayPartitionRepairKind.Gap => string.Create(
                CultureInfo.InvariantCulture,
                $"a gap; {check.GamesBack} games and {check.PartitionsBack} other partitions after it {(check.Repaired ? "are back" : "come back with the repair")}"),
            _ => string.Empty,
        };
        foreach (var line in new[] { kind.Length > 0 ? "Kind: " + kind + "." : string.Empty, check.Reason, check.Warning })
        {
            if (line.Length > 0)
            {
                to.WriteLine(line);
            }
        }

        return check.State == BayPartitionListState.Whole ? 0 : 1;
    }

    /// <summary>A partition as <c>part list</c> prints it, its name as a path carries it.</summary>
    public static string PartitionLine(BayPartition partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        var name = partition.Name.Length == 0 ? "(no name)" : BayWire.EscapeName(partition.Name);
        var remove = partition.MayRemove ? "may be removed" : "can't be removed" + (partition.Reason.Length > 0 ? ": " + partition.Reason : string.Empty);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"  {name} | {(partition.HoldsFiles ? "files" : "other")} | {partition.Megabytes} MB in {partition.Pieces} | {(partition.MayChange ? "files may change" : "read only")} | {remove}");
    }

    // The classes a copy's items would get under a folder (PATH_CLASSES): each relative path in the wire form, a folder's
    // ending in '/'.
    private static async Task<int> ClassesAsync(string host, string folder, string[] relatives)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var items = relatives.Select(relative => (relative.TrimEnd('/'), relative.EndsWith('/'))).ToArray();
        var verdicts = await bay.ClassifyPathsAsync(folder, items);
        for (var i = 0; i < items.Length; i++)
        {
            Console.WriteLine("  " + relatives[i] + " | " + Verdict(verdicts[i]));
        }

        return 0;
    }

    private static string Verdict(BayVerdict verdict) => verdict.Reason.Length > 0 ? verdict.Class + ": " + verdict.Reason : verdict.Class + ".";

    // What is under a path, as PATH_TREE counts it, a reply at a time.
    private static async Task<int> TreeAsync(string host, string path)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var clock = Stopwatch.StartNew();
        var replies = 0;
        var count = await bay.CountTreeAsync(path, new Reporter<BayTreeCount>(_ => replies++));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{count.Files} files and {count.Folders} folders under {path}, {count.Bytes} bytes; counted in {replies} replies, {clock.Elapsed.TotalSeconds:0.0} s."));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Names left out: {count.LeftOut}. Files of 4 GiB or more: {count.BigFiles}{(count.FirstBig is { } big ? ", the first " + big : string.Empty)}."));
        Console.WriteLine(count.Reason.Length > 0 ? "A delete is " + count.DeleteClass + ": " + count.Reason : "A delete is " + count.DeleteClass + ".");
        return 0;
    }

    // What `path get` asks for at a time: a file of up to 4 GiB less a byte never sits in memory whole.
    private const int GetRangeBytes = 16 << 20;

    // A file named "-" is only hashed, nothing written on this PC.
    private static async Task<int> GetAsync(string host, string path, string file)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        await using var output = file == "-" ? Stream.Null : new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
        return await GetAsync(bay, path, file, output, Console.Out, Console.Error);
    }

    /// <summary>
    /// path get: the file at <paramref name="path"/> read into <paramref name="output"/> (<see cref="GetIntoAsync"/>), its size,
    /// time and SHA-256 written to <paramref name="to"/>, 0. Its folder is listed first, and a read whose bytes differ in number
    /// from the size listed there is a failure (1, said on <paramref name="errors"/>), as a device's driver that fails a read at
    /// the same place every time ends it with no error. A read that fails says on <paramref name="errors"/> how far it came,
    /// then throws, so a USB stick taken out mid-read never gives a size and SHA-256 that look whole.
    /// </summary>
    public static async Task<int> GetAsync(LoadoutBayClient client, string path, string file, Stream output, TextWriter to, TextWriter errors)
    {
        var listed = await ListedSizeAsync(client, path);
        var clock = Stopwatch.StartNew();
        long got = 0;
        (long Bytes, string Sha256) read;
        try
        {
            read = await GetIntoAsync(client, path, output, GetRangeBytes, new Reporter<long>(bytes => got = bytes));
        }
        catch (LoadoutBayException)
        {
            errors.WriteLine(string.Create(CultureInfo.InvariantCulture, $"The read of {path} stopped after {got} bytes."));
            throw;
        }

        if (listed is { } size && read.Bytes != size)
        {
            errors.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Read {read.Bytes} bytes of {path}, but its folder lists {size}: the read ended early."));
            return 1;
        }

        to.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"Read {read.Bytes} bytes into {file} in {clock.Elapsed.TotalSeconds:0.0} s, SHA-256 {read.Sha256}."));
        return 0;
    }

    // The size the folder of path lists for its last name, as the path carries it, or else, on the USB stick and the hard
    // disk, in any case (the stick's FAT finds a name so; the hard disk's PFS, like a memory card's driver, compares names
    // exactly, so there that only follows the exact match); on a memory card only as typed. Null for a name it doesn't list,
    // a folder, or a file of 4 GiB or more, whose size it doesn't give.
    private static async Task<long?> ListedSizeAsync(LoadoutBayClient client, string path)
    {
        var slash = path.LastIndexOf('/');
        if (slash < 0)
        {
            return null;
        }

        var folder = path[..slash].EndsWith(':') ? path[..(slash + 1)] : path[..slash];
        var name = path[(slash + 1)..];
        var card = path.StartsWith("mc", StringComparison.OrdinalIgnoreCase);
        var files = (await client.ListPathAsync(folder, allNames: true)).Where(entry => !entry.IsFolder).ToList();
        var entry = files.Find(entry => entry.Wire == name)
            ?? (card ? null : files.Find(entry => string.Equals(entry.Wire, name, StringComparison.OrdinalIgnoreCase)));
        return entry is null || entry.Size == uint.MaxValue ? null : entry.Size;
    }

    /// <summary>
    /// Reads the file at <paramref name="path"/> into <paramref name="output"/> as it comes, <paramref name="rangeBytes"/> at a
    /// time, each PATH_READ at the offset the one before ended, so Loadout Bay goes on with the file it keeps open on the USB
    /// stick, up to 4 GiB less a byte: its size and SHA-256. A range comes short only where an empty reply ends it
    /// (<see cref="LoadoutBayClient.ReadPathRangeAsync(string, long, int, IProgress{long}?, CancellationToken)"/>): at the
    /// file's end, or where the device's driver fails the read where an ask starts, which path get tells by the size listed;
    /// two short replies in a row, the driver failing at the same place again, throw <see cref="BayReadStoppedException"/>.
    /// <paramref name="progress"/> gets the bytes read so far after each reply.
    /// </summary>
    public static async Task<(long Bytes, string Sha256)> GetIntoAsync(
        LoadoutBayClient client, string path, Stream output, int rangeBytes, IProgress<long>? progress = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long read = 0;
        while (true)
        {
            var asked = (int)Math.Min(rangeBytes, uint.MaxValue - read);
            var start = read;
            var part = asked > 0 ? await client.ReadPathRangeAsync(path, read, asked, progress is null ? null : new Reporter<long>(bytes => progress.Report(start + bytes))) : [];
            await output.WriteAsync(part);
            hash.AppendData(part);
            read += part.Length;
            if (part.Length < asked || asked == 0)
            {
                return (read, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
            }
        }
    }

    // --cancel-after <MB> cancels once that much is sent, as Cancel would; --new-card-file writes a new file on a memory card
    // straight to its name.
    private static async Task<int> PutAsync(string host, string file, string path, bool confirmed, string[] options)
    {
        long? cancelAfter = null;
        var newCardFile = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--cancel-after" when cancelAfter is null && i + 1 < options.Length
                    && long.TryParse(options[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var limit):
                    cancelAfter = limit << 20;
                    i++;
                    break;
                case "--new-card-file" when !newCardFile:
                    newCardFile = true;
                    break;
                default:
                    return 2;
            }
        }

        // A file is sent from the disk as it is read, so one of 2 GiB and more (up to 4 GiB less a byte) needs no array; its
        // SHA-256 is of the bytes read.
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = input.Length;
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        using var cancel = new CancellationTokenSource();
        long sent = 0;
        var progress = new Reporter<long>(bytes =>
        {
            sent = bytes;
            if (bytes >= cancelAfter)
            {
                cancel.Cancel();
            }
        });
        var clock = Stopwatch.StartNew();
        try
        {
            if (newCardFile)
            {
                var content = new byte[length];
                await input.ReadExactlyAsync(content);
                hash.AppendData(content);
                await bay.WriteNewCardFileAsync(path, content, confirmed, progress, cancel.Token);
            }
            else
            {
                await bay.WritePathAsync(path, new HashingStream(input, hash), length, confirmed, progress, cancel.Token);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            var cancelled = string.Create(CultureInfo.InvariantCulture, $"Cancelled after {sent} of {length} bytes; ");
            Console.WriteLine(cancelled + (newCardFile
                ? "Loadout Bay was asked to delete what it had of " + path + "."
                : path + " was not replaced, and Loadout Bay was asked to delete its .part."));
            return 0;
        }

        var sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"Wrote {length} bytes to {path} in {clock.Elapsed.TotalSeconds:0.0} s, SHA-256 {sha256}."));
        return 0;
    }

    // --created and --modified take a time in ISO 8601 (UTC unless it says its zone), --mode the permission bits in hex
    // (0x0001 read, 0x0002 write, 0x0004 execute, 0x0008 protected, 0x2000 hidden; other bits aren't sent).
    private static async Task<int> SetInfoAsync(string host, string path, bool confirmed, string[] options)
    {
        DateTime? created = null;
        DateTime? modified = null;
        ushort? mode = null;
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        for (var i = 0; i + 1 < options.Length; i += 2)
        {
            var value = options[i + 1];
            switch (options[i])
            {
                case "--created" when created is null && DateTime.TryParse(value, CultureInfo.InvariantCulture, Utc, out var time):
                    created = time;
                    break;
                case "--modified" when modified is null && DateTime.TryParse(value, CultureInfo.InvariantCulture, Utc, out var time):
                    modified = time;
                    break;
                case "--mode" when mode is null && ushort.TryParse(
                    value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value, NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out var bits):
                    mode = bits;
                    break;
                default:
                    return 2;
            }
        }

        if (options.Length % 2 != 0 || (created is null && modified is null && mode is null))
        {
            return 2;
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host);
        await bay.SetPathInfoAsync(path, created, modified, mode ?? 0, confirmed);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Set {path}: created {Told(created)}, modified {Told(modified)}, mode {(mode is { } given ? $"0x{given & BayWire.CardPermissionBits:X4}" : "as it was")}."));
        return 0;

        static string Told(DateTime? time) =>
            time is { } given ? given.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC" : "as it was";
    }

    // How far a folder's delete is, at each answer of Loadout Bay. A Loadout Bay before 0.12.0-dev.300 answers once, waited for by
    // what the path holds: a folder of many files, or a big file on the stick, takes minutes.
    internal static async Task DeleteAsync(LoadoutBayClient bay, string path, bool confirmed)
    {
        var count = await CountAsync(bay, path);
        var wait = BayWaits.Delete(path, count.Files + count.Folders, count.Bytes) + BayWaits.DeleteFile(path, count.Bytes);
        var clock = Stopwatch.StartNew();
        await bay.DeletePathAsync(path, confirmed, wait, new Reporter<BayDeleteProgress>(step => Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{clock.Elapsed.TotalSeconds:0.0} s: {step.FilesGone} of {step.Files} files and {step.FoldersGone} of {step.Folders} folders gone{(step.Done ? ", done" : string.Empty)}."))),
            biggestFile: Math.Max(1L << 32, count.Files == 1 ? count.Bytes : 0));
    }

    // A file on a memory card is copied to its new name.
    internal static async Task RenameAsync(LoadoutBayClient bay, string from, string to, bool confirmed) =>
        await bay.RenamePathAsync(from, to, confirmed, BayWaits.Rename(from, (await CountAsync(bay, from)).Bytes));

    // What is at a path; nothing where Loadout Bay can't count it, as the change itself then says what is wrong.
    private static async Task<BayTreeCount> CountAsync(LoadoutBayClient bay, string path)
    {
        try
        {
            return await bay.CountTreeAsync(path, null);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new BayTreeCount(0, 0, 0, 0, 0, null, BayPathClass.Free, string.Empty, true);
        }
    }

    private static async Task<int> ChangeAsync(string host, Func<LoadoutBayClient, Task> change, string done)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        await change(bay);
        Console.WriteLine(done);
        return 0;
    }

    // --- OPL's partition (Loadout Bay 0.12.0-dev.353 and later): the wire's figures, for tests ---

    private const uint CommandOplMove = 47;
    private const uint CommandOplSwitch = 48;
    private const uint CommandOplStatus = 49;
    private const uint CommandOplCancel = 50;

    private static readonly string[] OplSteps = ["none", "list", "make", "copy", "compare", "switch", "restart"];
    private static readonly string[] OplStates = ["none", "moving", "done", "cancelled", "failed"];
    private static readonly string[] OplReasons =
        ["none", "read", "write", "differs", "pieces", "can't copy", "room", "make", "setting", "record", "refused write", "refused write or a cut"];

    /// <summary><c>OPL_MOVE</c>'s payload, or <c>OPL_SWITCH</c>'s when <paramref name="megabytes"/> is null.</summary>
    internal static byte[] OplRequest(int? megabytes, string to, string from, string date, string id, bool confirmed)
    {
        var fields = megabytes is null ? 4 : 8;
        var request = new byte[fields + 36 + 36 + 12 + 16];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? 1u : 0u);
        if (megabytes is { } size)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)size);
        }

        Put(to, fields, 36);
        Put(from, fields + 36, 36);
        Put(date, fields + 72, 12);
        Put(id, fields + 84, 16);
        return request;

        void Put(string text, int offset, int size)
        {
            // An id fills its field; a name and a date keep a NUL after them.
            if (text.Length > (size == 16 ? size : size - 1) || text.Any(c => c is < ' ' or > '~'))
            {
                throw new ArgumentException("\"" + text + "\" doesn't fit in the request.");
            }

            Encoding.ASCII.GetBytes(text, request.AsSpan(offset));
        }
    }

    /// <summary><c>OPL_STATUS</c>'s reply in one line.</summary>
    internal static string OplStatusText(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 328)
        {
            throw new FormatException("The answer has " + reply.Length.ToString(CultureInfo.InvariantCulture) + " bytes, not 328.");
        }

        var words = new uint[14];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(reply[(i * 4)..]);
        }

        var done = BinaryPrimitives.ReadUInt64LittleEndian(reply[24..]);
        var bytes = BinaryPrimitives.ReadUInt64LittleEndian(reply[32..]);
        var job = words[1] switch { 0 => "no job", 1 => "move", 2 => "switch", var other => other.ToString(CultureInfo.InvariantCulture) };
        var path = Text(reply[72..]);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(words[0] != 0 ? "running" : "not running")}, {job}, step={Name(OplSteps, words[2])}, may cancel={words[3]}, files={words[4]}/{words[5]}, bytes={done}/{bytes}, state={Name(OplStates, words[10])}, why={Name(OplReasons, words[11])}, status={(int)words[12]}, removed={words[13]}, id={Text(reply.Slice(56, 16))}{(path.Length > 0 ? ", path=" + path : "")}");

        static string Name(string[] names, uint value) => value < names.Length ? names[value] : value.ToString(CultureInfo.InvariantCulture);

        static string Text(ReadOnlySpan<byte> field)
        {
            var end = field.IndexOf((byte)0);
            return Encoding.ASCII.GetString(end < 0 ? field : field[..end]);
        }
    }

    // A command's payload when it worked; its refusal, with the reason it carries, or its status as an error.
    private static async Task<byte[]> OplExchangeAsync(LoadoutBayClient bay, uint command, byte[] request)
    {
        // The setup is looked at anew before a job, which takes seconds on a big disk.
        var (status, payload) = await bay.ExchangeAsync(command, request, CancellationToken.None, TimeSpan.FromMinutes(2));
        if (status == 0)
        {
            return payload;
        }

        var end = Array.IndexOf(payload, (byte)0);
        var reason = Encoding.UTF8.GetString(payload, 0, end < 0 ? payload.Length : end);
        throw new LoadoutBayException(reason.Length > 0 ? reason : "Loadout Bay refused the command.", status);
    }

    private static async Task<int> OplStatusAsync(string host)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        Console.WriteLine(OplStatusText(await OplExchangeAsync(bay, CommandOplStatus, [])));
        return 0;
    }

    // The partition OPL uses is asked first, as Loadout's question names it; the run tag is the job's id.
    private static async Task<int> OplChangeAsync(string host, int? megabytes, string to, bool confirmed)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var from = (await bay.GetConsoleInfoAsync()).OplPartition;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var request = OplRequest(megabytes, to, from, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), id, confirmed);
        await OplExchangeAsync(bay, megabytes is null ? CommandOplSwitch : CommandOplMove, request);
        Console.WriteLine("Begun: " + from + " to " + to + ", id=" + id);
        Console.WriteLine(OplStatusText(await OplExchangeAsync(bay, CommandOplStatus, [])));
        return 0;
    }

    private static async Task<int> OplCancelAsync(string host, uint what, string id)
    {
        var request = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(request, what);
        if (id.Length > 16 || id.Any(c => c is < ' ' or > '~'))
        {
            throw new ArgumentException("An id has up to 16 letters and digits.");
        }

        Encoding.ASCII.GetBytes(id, request.AsSpan(4));
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        await OplExchangeAsync(bay, CommandOplCancel, request);
        Console.WriteLine(what == 0 ? "Stopping." : "Settled.");
        Console.WriteLine(OplStatusText(await OplExchangeAsync(bay, CommandOplStatus, [])));
        return 0;
    }

    // As OPL lists an app: APPS/<name> in its partition (OPL/APPS/<name> in one not named +...), holding the ELF and
    // a title.cfg that names it.
    private static async Task<int> InstallAppAsync(string host, string elfFile, bool confirmed, string[] options)
    {
        string? name = null;
        string? title = null;
        for (var i = 0; i + 1 < options.Length; i += 2)
        {
            switch (options[i])
            {
                case "--name":
                    name = options[i + 1];
                    break;
                case "--title":
                    title = options[i + 1];
                    break;
                default:
                    return 2;
            }
        }

        if (options.Length % 2 != 0 || name is null || title is null)
        {
            return 2;
        }

        var elfName = Path.GetFileName(elfFile);
        if (!BayWire.IsPathName(name) || !BayWire.IsPathName(elfName) || elfName.Length > BayWire.PathWriteNameMaxBytes
            || title.Length == 0 || title.Any(char.IsControl))
        {
            Console.Error.WriteLine("The folder and the ELF's file name take letters, digits, spaces, '_', '.', '-', '+', '(' and ')' (the file name at most 59), and the title one line.");
            return 1;
        }

        var elf = await File.ReadAllBytesAsync(elfFile);
        if (!IsPs2Elf(elf))
        {
            Console.Error.WriteLine(elfFile + " is not a PS2 program: a 32-bit little-endian MIPS ELF.");
            return 1;
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var info = await bay.GetConsoleInfoAsync();
        if (info.OplPartition.Length == 0)
        {
            Console.Error.WriteLine("Loadout Bay found no OPL partition on the PS2's hard disk. OPL makes it the first time it lists games from the hard disk.");
            return 1;
        }

        // Each file takes up to a zone more than its bytes, and a file written over stays beside the new one as its .bak.
        var needed = elf.Length + (2 * BayUpgrade.SaveOverheadBytes);
        if (info.OplFreeBytes < needed)
        {
            Console.Error.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"OPL's partition has {info.OplFreeBytes} bytes free, and the app needs about {needed}."));
            return 1;
        }

        // A partition's root is there, and making it is refused.
        var root = "hdd0:" + info.OplPartition;
        if (!info.OplPartition.StartsWith('+'))
        {
            root += "/OPL";
            await bay.MakeFolderAsync(root, confirmed);
        }

        var folder = root + "/APPS/" + name;
        await bay.MakeFolderAsync(root + "/APPS", confirmed);
        await bay.MakeFolderAsync(folder, confirmed);
        var clock = Stopwatch.StartNew();
        await bay.WritePathAsync(folder + "/" + elfName, elf, confirmed);
        await bay.WritePathAsync(folder + "/title.cfg", Encoding.UTF8.GetBytes("title=" + title + "\nboot=" + elfName + "\n"), confirmed);
        var free = await bay.GetOplFreeBytesAsync();
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Installed \"{title}\" in {folder}: {elfName} ({elf.Length} bytes, SHA-256 {Sha256(elf)}) and title.cfg, in {clock.Elapsed.TotalSeconds:0.0} s. OPL's partition has {free} bytes free."));
        return 0;
    }

    // Each slot's card, as CARD_INFO tells it. With --watch, the setup is found first (CONSOLE_INFO), so the swap sign counts
    // from then, and the slots are asked again every 2 seconds for that long, which keeps the connection, each change
    // printed; then a slot that shows the sign gets a folder made on it, which Loadout Bay refuses with -ESTALE.
    private static async Task<int> CardInfoAsync(string host, int? watchSeconds)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        if (watchSeconds is not null)
        {
            await bay.GetConsoleInfoAsync();
        }

        var slots = await bay.GetCardInfoAsync();
        PrintSlots(slots);
        if (watchSeconds is not { } seconds)
        {
            return 0;
        }

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            var now = await bay.GetCardInfoAsync();
            if (!now.SequenceEqual(slots))
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"After {clock.Elapsed.TotalSeconds:0} s:"));
                PrintSlots(now);
                slots = now;
            }
        }

        for (var i = 0; i < slots.Count; i++)
        {
            if (!slots[i].Swapped)
            {
                continue;
            }

            var folder = (i == 0 ? "mc0:/" : "mc1:/") + "LOADOUT-SWAP-CHECK";
            try
            {
                await bay.MakeFolderAsync(folder, confirmed: true);
                await bay.DeletePathAsync(folder, confirmed: true);
                Console.Error.WriteLine("Loadout Bay made " + folder + " on a swapped card, and was asked to delete it again.");
                return 1;
            }
            catch (BayCardSwappedException ex)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Making {folder} was refused: {ex.Message} (status {ex.Status})"));
            }
        }

        return 0;
    }

    private static void PrintSlots(IReadOnlyList<BayCardSlot> slots)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            var size = slots[i].SizeKb > 0 ? string.Create(CultureInfo.InvariantCulture, $"size {slots[i].SizeKb} KB") : "size not known";
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  Memory card {i + 1}: {slots[i].Kind} | {slots[i].FreeKb} KB free | {size} | {(slots[i].Swapped ? "swapped since the setup was found" : "not swapped")}"));
        }
    }

    // ELF32, little-endian, MIPS: what the PS2's EE runs.
    private static bool IsPs2Elf(byte[] elf) =>
        elf.Length >= 52 && elf.AsSpan().StartsWith("\u007FELF"u8) && elf[4] == 1 && elf[5] == 1 && elf[18] == 8 && elf[19] == 0;

    private static string Sha256(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>Reads on from a stream, each byte read also hashed, so a file sent as it is read has its SHA-256.</summary>
    private sealed class HashingStream(Stream inner, IncrementalHash hash) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            hash.AppendData(buffer, offset, read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            hash.AppendData(buffer.Span[..read]);
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Hands each count on as it comes, on the caller's thread.</summary>
    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
