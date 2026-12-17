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
    /// Runs <c>console</c>, <c>path ...</c>, <c>app install ...</c> or <c>card ...</c> (<paramref name="args"/> starts with the command)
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
                ["path", "get", var path, var file] => await GetAsync(host, path, file),
                ["path", "put", var file, var path, .. var options] => await PutAsync(host, file, path, confirmed, options),
                ["path", "setinfo", var path, .. var options] => await SetInfoAsync(host, path, confirmed, options),
                ["path", "rm", var path] => await ChangeAsync(host, client => client.DeletePathAsync(path, confirmed), "Deleted " + path + "."),
                ["path", "mkdir", var path] => await ChangeAsync(host, client => client.MakeFolderAsync(path, confirmed), "Made the folder " + path + "."),
                ["path", "mv", var from, var to] => await ChangeAsync(host, client => client.RenamePathAsync(from, to, confirmed), "Renamed " + from + " to " + to + "."),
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
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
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

    private static async Task<int> GetAsync(string host, string path, string file)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        var content = await bay.ReadPathAsync(path);
        await File.WriteAllBytesAsync(file, content);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Read {content.Length} bytes into {file}, SHA-256 {Sha256(content)}."));
        return 0;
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

        var content = await File.ReadAllBytesAsync(file);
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
                await bay.WriteNewCardFileAsync(path, content, confirmed, progress, cancel.Token);
            }
            else
            {
                await bay.WritePathAsync(path, content, confirmed, progress, cancel.Token);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            var cancelled = string.Create(CultureInfo.InvariantCulture, $"Cancelled after {sent} of {content.Length} bytes; ");
            Console.WriteLine(cancelled + (newCardFile
                ? "Loadout Bay was asked to delete what it had of " + path + "."
                : path + " was not replaced, and Loadout Bay was asked to delete its .part."));
            return 0;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Wrote {content.Length} bytes to {path} in {clock.Elapsed.TotalSeconds:0.0} s, SHA-256 {Sha256(content)}."));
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

    private static async Task<int> ChangeAsync(string host, Func<LoadoutBayClient, Task> change, string done)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host);
        await change(bay);
        Console.WriteLine(done);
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

    /// <summary>Hands each count on as it comes, on the caller's thread.</summary>
    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
