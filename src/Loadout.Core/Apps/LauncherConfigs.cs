using System.Text;
using Loadout.Bay;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Apps;

/// <summary>
/// A launcher's settings file that starts Loadout Bay: <see cref="Launcher"/> is the launcher's name (such as
/// "FreeMcBoot"), <see cref="ConfigPath"/> the file and <see cref="Where"/> how the user starts Loadout Bay from it
/// ("Loadout Bay in the menu" or "hold L2 while the PS2 starts"). <see cref="Added"/> is true when Loadout added the
/// entry to this file, false when it was there already.
/// </summary>
public sealed record BayEntryFile(string Launcher, string ConfigPath, string Where, bool Added);

/// <summary>
/// What <see cref="LauncherConfigs.AddAsync"/> did. <see cref="Files"/> lists every settings file the launchers read
/// that now starts Loadout Bay, each with its launcher and where to find Loadout Bay. <see cref="Added"/> is true when
/// Loadout wrote at least one and, after the call, every file that can take the entry has it (the test
/// <see cref="LauncherConfigs.HasEntryAsync"/> uses); <see cref="AlreadyThere"/> when it wrote none because every such
/// file had it. A file that failed (the guard refused it, or it could not be read or written) means neither is true, and
/// <see cref="Reason"/> says why; files already written stay written, each with its <c>.bak</c>. <see cref="Reason"/> may
/// also hold notes on files that can not take an entry at all. With nothing in <see cref="Files"/> nor in
/// <see cref="Perhaps"/> nothing was changed.
/// </summary>
public sealed record BayEntryResult(bool Added, bool AlreadyThere, IReadOnlyList<BayEntryFile> Files, string Reason)
{
    /// <summary>
    /// Files whose change was sent but never confirmed, as when the connection was lost before Loadout Bay's reply:
    /// Loadout Bay may have made it, so each may start Loadout Bay now. They aren't in <see cref="Files"/>, and the
    /// result is neither Added nor AlreadyThere.
    /// </summary>
    public IReadOnlyList<BayEntryFile> Perhaps { get; init; } = [];
}

/// <summary>Whether Loadout Bay can be started from a launcher, by what <see cref="LauncherConfigs.PlanAsync"/> read.</summary>
public enum BayEntryState
{
    /// <summary>Every settings file the launchers read that can take Loadout Bay's entry has it.</summary>
    InMenu,

    /// <summary>A file can take the entry and doesn't have it yet, and nothing keeps it from being added.</summary>
    CanAdd,

    /// <summary>No entry can be added: <see cref="BayEntryPlan.Why"/> says why, or is empty when no launcher was found.</summary>
    CantAdd,
}

/// <summary>
/// A settings file a launcher reads (<see cref="LauncherConfigs"/>), and Loadout Bay's entry in it: <see cref="HasEntry"/>
/// when it is there, else what adding it would do. <see cref="Key"/> is PS2BBL's button that starts Loadout Bay, or would
/// (<c>L2</c>); null for a menu. <see cref="Problem"/> says in plain words why the entry can't go into this file, empty
/// when it can; <see cref="Blocks"/> is true when that problem keeps every file from getting it, as the guard refusing
/// the file or a file that can't be read does, since adding it then fails halfway.
/// </summary>
public sealed record BayEntrySpot(string Launcher, string Kind, string ConfigPath, bool HasEntry, string? Key, string Problem, bool Blocks)
{
    /// <summary>The file's name, such as <c>FREEMCB.CNF</c>.</summary>
    public string FileName => LauncherConfigs.FileName(ConfigPath);

    /// <summary>Where the file is, in words: "on the hard disk", "on memory card 1", "on the USB stick".</summary>
    public string Place => LauncherConfigs.Place(ConfigPath);

    /// <summary>True for a launcher with a menu (Free HDBoot, FreeMcBoot, OSDMenu, FunTuna); false for PS2BBL's buttons.</summary>
    public bool IsMenu => Kind != "ps2bbl";

    /// <summary>
    /// For an entry that is there, the partition OPL left whose Loadout Bay it starts, as a menu may go on doing after a change of OPL's partition;
    /// null where it starts the one in OPL's own.
    /// </summary>
    public string? From { get; init; }

    /// <summary>True when the entry isn't there and can be added.</summary>
    public bool CanAdd => !HasEntry && Problem.Length == 0;

    /// <summary>True for a file on the USB stick, whose entry is there only while the stick is in the PS2.</summary>
    public bool OnStick => ConfigPath.StartsWith("mass", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// What adding Loadout Bay's entry to the launchers would do, read before anything is written, so a question can name
/// each file and PS2BBL's button first: <see cref="State"/>, the settings files the launchers read
/// (<see cref="Spots"/>), and <see cref="Why"/> no entry can be added, in plain words.
/// </summary>
public sealed record BayEntryPlan(BayEntryState State, IReadOnlyList<BayEntrySpot> Spots, string Why)
{
    /// <summary>The files that have Loadout Bay's entry or would get it.</summary>
    public IReadOnlyList<BayEntrySpot> Targets => [.. Spots.Where(spot => spot.HasEntry || spot.CanAdd)];

    /// <summary>The files that would get the entry.</summary>
    public IReadOnlyList<BayEntrySpot> Missing => [.. Spots.Where(spot => spot.CanAdd)];
}


/// <summary>
/// Loadout Bay's own item in a launcher's menu (Free HDBoot, FreeMcBoot, OSDMenu, PS2BBL), so that if an update of OPL
/// fails, Loadout Bay can still be started to put the old OPL back. Only Loadout Bay on the PS2's hard disk gets one,
/// and only a launcher that can start something from the hard disk takes it.
/// </summary>
public static class LauncherConfigs
{
    private const string BayName = "Loadout Bay";

    private const string FmcbKind = "fmcb";

    private const string Ps2bblKind = "ps2bbl";

    // OSDMenu MBR's OSDMBR.CNF, which has no menu.
    internal const string OsdmbrKind = "osdmbr";

    private const string FuntunaKind = "funtuna";

    // PS2BBL's buttons that Loadout Bay's entry may take, in the order they are tried; PS2 Setup's Ps2bblFile.FreeKeys
    // offers free buttons in this order too.
    internal static readonly string[] Ps2bblKeys = ["L2", "R2", "L1", "L3", "R3"];

    /// <summary>Why HOSDMenu's menu on a PSBBN Definitive disk is left as it is (<see cref="IsPsbbnMenu"/>).</summary>
    internal const string PsbbnMenu = "PSBBN's installer rebuilds this menu each time you sync from the PC, so Loadout leaves it as it is.";

    /// <summary>
    /// The launcher a settings file belongs to, by its kind (<see cref="BayLauncher.Kind"/>) and its file's name:
    /// FREEHDB.CNF is Free HDBoot's, FREEMCB.CNF FreeMcBoot's, OSDMENU.CNF OSDMenu's (HOSDMenu's on the hard disk),
    /// OSDMBR.CNF OSDMenu's, PS2BBL's files PS2BBL's, FunTuna's FunTuna's. Null for any other.
    /// </summary>
    public static string? LauncherName(string kind, string configPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        var file = FileName(configPath);
        return kind switch
        {
            FmcbKind when file.Equals("FREEHDB.CNF", StringComparison.OrdinalIgnoreCase) => "Free HDBoot",
            FmcbKind when file.Equals("FREEMCB.CNF", StringComparison.OrdinalIgnoreCase) => "FreeMcBoot",
            FmcbKind when file.Equals("OSDMENU.CNF", StringComparison.OrdinalIgnoreCase)
                => configPath.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase) ? "HOSDMenu" : "OSDMenu",
            Ps2bblKind => "PS2BBL",
            OsdmbrKind => "OSDMenu",
            FuntunaKind => "FunTuna",
            _ => null,
        };
    }

    /// <summary>A settings file's name, such as <c>FREEMCB.CNF</c>, without its folders.</summary>
    public static string FileName(string configPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        return configPath[(configPath.LastIndexOfAny(['/', ':']) + 1)..];
    }

    /// <summary>
    /// Where a path on the console is, in words, as the PS2 labels its slots, for a path Loadout Bay takes
    /// (<c>mc0:/…</c>, <c>mass0:/…</c>) and one a launcher's settings hold (<c>mc?:/…</c>, <c>mass:/…</c>): "on memory card 1"
    /// or "2", "on either memory card", "on a memory card emulator's SD card", "on the hard disk's exFAT part", "on the SD
    /// card in slot 2" (MX4SIO, PS2BBL's <c>massX:</c>), "on the USB stick" (<c>mass</c> and <c>usb</c> with any device
    /// number or <c>?</c>), "in the PSX's own memory", "on the second hard disk", else "on the hard disk".
    /// </summary>
    public static string Place(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Starts("mc0:") ? "on memory card 1"
            : Starts("mc1:") ? "on memory card 2"
            : Starts("mc?:") ? "on either memory card"
            : Starts("mmce") ? "on a memory card emulator's SD card"
            : Device("ata") ? "on the hard disk's exFAT part"
            : Starts("mx4sio:") || Starts("massX:") ? "on the SD card in slot 2"
            : Starts("mass") || Device("usb") ? "on the USB stick"
            : Starts("xfrom:") ? "in the PSX's own memory"
            : Starts("hdd1:") ? "on the second hard disk"
            : "on the hard disk";

        bool Starts(string device) => path.StartsWith(device, StringComparison.OrdinalIgnoreCase);

        // A device by its name, then ':' or one character (its number, or ? for any) and ':', as OSDMenu's ata0: and usb?:.
        bool Device(string name) =>
            Starts(name) && path.Length > name.Length && (path[name.Length] == ':' || (path.Length > name.Length + 1 && path[name.Length + 1] == ':'));
    }

    /// <summary>
    /// Loadout Bay's file on the hard disk as a launcher's settings write it (<c>hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf</c>),
    /// in OPL's <c>APPS</c> folder, or null when the console has no OPL partition.
    /// </summary>
    public static string? BayEntryPath(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info.OplPartition.Length == 0
            ? null
            : "hdd0:" + info.OplPartition + ":pfs:" + (info.OplPartition.StartsWith('+') ? "/APPS/" : "/OPL/APPS/")
                + PsApps.LoadoutBayFolder + "/loadout-bay.elf";
    }

    /// <summary>
    /// True when the settings of a launcher of <paramref name="kind"/> already start <paramref name="bayPath"/> from a menu
    /// item or a button, in the path's own case after the device: the hard disk tells cases apart, so an item that names it
    /// in other capitals starts nothing. FunTuna's never start a path on the hard disk: it has no hard disk driver.
    /// </summary>
    public static bool HasBayEntry(string kind, string text, string bayPath)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(bayPath);
        if (kind == FuntunaKind && OnHardDiskPath(bayPath))
        {
            return false;
        }

        foreach (var (key, value) in Pairs(text))
        {
            var isStart = kind switch
            {
                FmcbKind or FuntunaKind => IsItemPath(key),
                Ps2bblKind => key.StartsWith("LK_", StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            if (isStart && SamePath(value, bayPath))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The settings of the launcher's file at <paramref name="configPath"/> with Loadout Bay added, keeping every other
    /// byte and the file's line ending, and how the user starts it; or null when there is nothing to add: a kind that
    /// takes no entry (OSDMBR), FunTuna for a path on the hard disk (it has no hard disk driver), an entry already there,
    /// no free button or item number at all, or a launcher on a card or stick whose settings name no path on the hard
    /// disk, as proof that it can start from there. A menu item takes the number PS2 Setup's Add item… gives one, by its
    /// launcher (<see cref="MenuFile.NewNumber"/>: for OSDMenu and HOSDMenu the one after the highest, up to 200, else the
    /// first free; for FreeMcBoot, Free HDBoot and FunTuna the one after the highest below 98, above the items Free HDBoot
    /// numbers 98 to 100 to keep them at the bottom), its lines at the file's end as Add item… writes them. With no such
    /// number there (97 and 98 taken), a file Loadout reads every line of gets what Add item… writes
    /// (<see cref="MenuFile.Add"/>: the items above the bottom ones numbered from 1, the new one after them), and any other
    /// file the first free number (<see cref="MenuFile.FirstFreeNumber"/>, below 98 while one is free there).
    /// </summary>
    public static (string Text, string Where)? AddBayEntry(string kind, string configPath, string text, string bayPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(bayPath);
        var onHardDisk = configPath.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase);
        if (kind is not (FmcbKind or Ps2bblKind or FuntunaKind) || HasBayEntry(kind, text, bayPath)
            || (kind == FuntunaKind ? OnHardDiskPath(bayPath) : !(onHardDisk || NamesHardDisk(text))))
        {
            return null;
        }

        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var start = text.Length == 0 || text.EndsWith('\n') ? text : text + newline;
        if (kind is FmcbKind or FuntunaKind)
        {
            // The number and the lines PS2 Setup's Add item… gives the item too, by the launcher's rules (FreeMcBoot's for a
            // file of another name).
            var family = (LauncherName(kind, configPath) is { } launcher ? StartupMenus.FamilyOf(launcher) : null) ?? MenuFamily.FreeMcBoot;
            var used = Pairs(text).Select(pair => ItemNumber(pair.Key)).OfType<int>().ToList();
            var item = MenuFile.NewNumber(family, used);
            if (item is null)
            {
                var menu = MenuFile.Parse(family, Encoding.Latin1.GetBytes(text));
                if (menu.Strict)
                {
                    return menu.IsFull ? null : (Encoding.Latin1.GetString(menu.Add(BayName, [bayPath], []).ToBytes()), "Loadout Bay in the menu");
                }

                item = MenuFile.FirstFreeNumber(family, used);
                if (item is null)
                {
                    return null;
                }
            }

            return (start + string.Concat(MenuFile.NewItemLines(item.Value, BayName, [bayPath], []).Select(line => line + newline)), "Loadout Bay in the menu");
        }

        var keys = Pairs(text).Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var button in Ps2bblKeys)
        {
            if (!keys.Any(key => IsButtonKey(key, button)))
            {
                return (start + "LK_" + button + "_E1 = " + bayPath + newline, "hold " + button + " while the PS2 starts");
            }
        }

        return null;
    }


    /// <summary>
    /// True when Loadout Bay is in <c>APPS/Loadout-Bay</c> on the PS2's hard disk and every settings file the launchers
    /// read that can take an entry already starts it, or the one in a partition OPL left, as the update's plan needs.
    /// Settings that can't be read count as no entry.
    /// </summary>
    public static async Task<bool> HasEntryAsync(LoadoutBayClient bay, BayConsoleInfo info, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        if (info.ConfigUnparsed || BayEntryPath(info) is not { } bayPath)
        {
            return false;
        }

        try
        {
            if (!await BayIsOnHardDiskAsync(bay, info, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var has = 0;
            foreach (var (launcher, _) in EffectiveFiles(info))
            {
                var text = Encoding.Latin1.GetString(await WholeFile.ReadAsync(bay, launcher.ConfigPath, cancellationToken).ConfigureAwait(false));
                if (await StartedAsync(bay, info, launcher.Kind, text, bayPath, cancellationToken).ConfigureAwait(false) is not null)
                {
                    has++;
                }
                else if (!IsPsbbnMenu(info, launcher) && AddBayEntry(launcher.Kind, launcher.ConfigPath, text, bayPath) is not null)
                {
                    return false;
                }
            }

            return has > 0;
        }
        catch (LoadoutBayException)
        {
            return false;
        }
    }

    /// <summary>
    /// Adds Loadout Bay to every settings file on the PS2 that a launcher reads and that can take it: reads each file,
    /// adds the item and writes it back with a yes from the user (Loadout Bay keeps the old file as <c>.bak</c>). With
    /// <paramref name="copies"/>, each file is first copied to this PC as PS2 Setup copies the files it replaces, all of
    /// this call's in one folder under <paramref name="copiesRoot"/> (<see cref="SetupCopies.RootIn"/>), needed with it, and
    /// each with <paramref name="info"/>'s console key, so PS2 Setup's Restore previous menu… can bring it back; a file
    /// whose copy can't be kept isn't written, and the result says why. A file that a launcher doesn't read, because
    /// another one of higher priority shadows it, is never written, nor HOSDMenu's menu on a PSBBN Definitive disk, which
    /// PSBBN's installer writes again at each sync. Changes nothing, and says why, when Loadout couldn't read the
    /// launchers' settings, Loadout Bay isn't on the hard disk, no launcher has a menu to add to, or Loadout Bay's guard
    /// refuses the file (a multi-install memory card, for one), and leaves out a file whose item would pass the files that
    /// guard keeps track of (<see cref="MenuTargets.GuardOver"/>, as <see cref="SetupSaver"/>'s saves count them). Each write
    /// is noted first with its copy's time (<see cref="PendingWrite"/>), at <paramref name="host"/>, needed with
    /// <paramref name="copies"/>, and the note goes once the file reads back as sent or as it was: so a write cut short is
    /// found at the next Connect (<see cref="CutShort"/>), which offers to restore the file, as one of PS2 Setup's is. A file
    /// on the USB stick that a rename cut short holds (<paramref name="pcCopies"/>, <see cref="PcCopies.WhyHeldAsync"/>) is left.
    /// </summary>
    public static async Task<BayEntryResult> AddAsync(
        LoadoutBayClient bay, BayConsoleInfo info, CancellationToken cancellationToken, SetupCopyStore? copies = null, string? copiesRoot = null, string? host = null, PcCopies? pcCopies = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        if (copies is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(host);
            ArgumentException.ThrowIfNullOrWhiteSpace(copiesRoot);
        }

        if (info.ConfigUnparsed)
        {
            return Refused("Loadout couldn't read the launcher's settings, so it adds nothing to them.");
        }

        if (BayEntryPath(info) is not { } bayPath)
        {
            return Refused("Loadout Bay didn't find OPL's partition on the PS2's hard disk.");
        }

        var effective = EffectiveFiles(info).ToList();
        if (effective.Count == 0)
        {
            return Refused("Loadout found no launcher menu on the PS2 that it can add Loadout Bay to.");
        }

        if (!await BayIsOnHardDiskAsync(bay, info, cancellationToken).ConfigureAwait(false))
        {
            return Refused("Loadout Bay isn't on the PS2's hard disk, so a menu item could not start it.");
        }

        var reasons = new List<string>();
        var files = new List<BayEntryFile>();
        var perhaps = new List<BayEntryFile>();
        var when = DateTimeOffset.Now;
        var kept = copies is null ? null : new SaveCopies(copies, copiesRoot!, when, info.ConsoleKey);
        PendingWrite? older = null;
        var wrote = false;
        var failed = false;
        foreach (var (launcher, name) in effective)
        {
            byte[] content;
            string text;
            (string Path, string? From)? started;
            try
            {
                content = await WholeFile.ReadAsync(bay, launcher.ConfigPath, cancellationToken).ConfigureAwait(false);
                text = Encoding.Latin1.GetString(content);
                started = await StartedAsync(bay, info, launcher.Kind, text, bayPath, cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex)
            {
                reasons.Add(ex.Message);
                failed = true;
                continue;
            }

            var onHardDisk = OnHardDisk(launcher);
            if (started is { } there)
            {
                files.Add(new BayEntryFile(name, launcher.ConfigPath, WhereOf(launcher.Kind, text, there.Path), false));
                continue;
            }

            if (IsPsbbnMenu(info, launcher))
            {
                reasons.Add(PsbbnMenu);
                continue;
            }

            if (AddBayEntry(launcher.Kind, launcher.ConfigPath, text, bayPath) is not { } added)
            {
                reasons.Add(launcher.Kind == FuntunaKind
                    ? launcher.ConfigPath + " is FunTuna's, and FunTuna can't start programs from the hard disk."
                    : !onHardDisk && !NamesHardDisk(text)
                    ? launcher.ConfigPath + " starts nothing from the PS2's hard disk, so a menu item for Loadout Bay would not start there."
                    : launcher.ConfigPath + " has no free place for Loadout Bay.");
                continue;
            }

            var written = Encoding.Latin1.GetBytes(added.Text);
            // Each file gets the one path, so two files add no more than one does.
            var more = MenuTargets.GuardValues(written).Except(MenuTargets.GuardValues(content), StringComparer.OrdinalIgnoreCase).ToList();
            if (written.Length > SetupSaver.MaxMenuBytes)
            {
                reasons.Add(SetupSaver.TooLong + " So it left " + FileName(launcher.ConfigPath) + " as it was.");
                failed = true;
                continue;
            }

            if (MenuTargets.GuardOver(info, more))
            {
                reasons.Add(SetupSaver.TooManyFiles + " So it left " + FileName(launcher.ConfigPath) + " as it was.");
                failed = true;
                continue;
            }

            try
            {
                if (pcCopies is not null && await pcCopies.WhyHeldAsync(bay, info.ConsoleKey, launcher.ConfigPath, cancellationToken).ConfigureAwait(false) is { } held)
                {
                    reasons.Add(held);
                    failed = true;
                    continue;
                }
            }
            catch (LoadoutBayException ex)
            {
                reasons.Add(ex.Message);
                failed = true;
                continue;
            }

            // The copy on this PC comes first: without it, the file stays as it is.
            if (kept?.Keep(launcher.ConfigPath, content) is { } copyFailure)
            {
                reasons.Add("Loadout couldn't keep a copy of " + FileName(launcher.ConfigPath) + " on this PC, so it left the file on the PS2 as it was. " + copyFailure);
                failed = true;
                continue;
            }

            if (NoteWrite(launcher.ConfigPath, written) is { } noteFailure)
            {
                reasons.Add("Loadout couldn't note on this PC that it changes " + FileName(launcher.ConfigPath) + ", so it left the file on the PS2 as it was. " + noteFailure);
                failed = true;
                continue;
            }

            var committing = false;
            try
            {
                await bay.WritePathAsync(
                    launcher.ConfigPath, written, confirmed: true, null, () => committing = true, cancellationToken)
                    .ConfigureAwait(false);
                if (copies is not null && !SetupSaver.SameBytes(await ReadBackAsync(launcher.ConfigPath, written.LongLength).ConfigureAwait(false), written))
                {
                    // The note stays: the next Connect looks at the file again.
                    reasons.Add(FileName(launcher.ConfigPath) + " doesn't read back as Loadout Bay wrote it.");
                    failed = true;
                    perhaps.Add(new BayEntryFile(name, launcher.ConfigPath, added.Where, true));
                    continue;
                }

                ClearNote(launcher.ConfigPath, written: true);
                files.Add(new BayEntryFile(name, launcher.ConfigPath, added.Where, true));
                wrote = true;
            }
            catch (BayGuardException ex)
            {
                // Refused before anything changed.
                ClearNote(launcher.ConfigPath);
                reasons.Add(ex.Reason.Length > 0 ? ex.Reason : ex.Message);
                failed = true;
            }
            catch (LoadoutBayException ex)
            {
                reasons.Add(ex.Message);
                failed = true;
                if (committing)
                {
                    // The request that makes the file the new one went: Loadout Bay may have made it.
                    perhaps.Add(new BayEntryFile(name, launcher.ConfigPath, added.Where, true));
                }

                await SettleAsync(launcher.ConfigPath, content, written).ConfigureAwait(false);
            }
        }

        var done = !failed && files.Count > 0;
        return new BayEntryResult(done && wrote, done && !wrote, files, string.Join(" ", reasons.Distinct(StringComparer.Ordinal))) { Perhaps = perhaps };

        Task<byte[]?> ReadBackAsync(string path, long size) => SetupSaver.ReadOrNullAsync(bay, path, size, whole: false, cancellationToken);

        // Notes the write about to start, so a write cut short is found at the next Connect; null, or why it couldn't.
        string? NoteWrite(string path, byte[] content)
        {
            try
            {
                older = copies?.NoteOf(host!, path, info.ConsoleKey);
                copies?.Note(new PendingWrite(host!, path, content.LongLength, SetupSaver.Sha256(content), when) { ConsoleKey = info.ConsoleKey });
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ex.Message;
            }
        }

        // Written: every note of this PS2's file goes. Not changed: its own goes, and that of an older save cut short is back.
        void ClearNote(string path, bool written = false)
        {
            try
            {
                copies?.Clear(host!, path, written ? info.ConsoleKey : null);
                if (!written && older is not null)
                {
                    copies?.Note(older);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A note that stays is checked at the next Connect, which clears it for a whole file.
            }
        }

        // After a failure: the note goes once the file reads back as sent or as it was; one that can't be read keeps it.
        async Task SettleAsync(string path, byte[] old, byte[] sent)
        {
            if (copies is null)
            {
                return;
            }

            try
            {
                var back = await ReadBackAsync(path, Math.Max(old.LongLength, sent.LongLength)).ConfigureAwait(false);
                var written = SetupSaver.SameBytes(back, sent);
                if (written || SetupSaver.SameBytes(back, old))
                {
                    ClearNote(path, written);
                }
            }
            catch (LoadoutBayException)
            {
                // Left for the next Connect, which reads it again.
            }
        }
    }

    /// <summary>
    /// Reads each settings file the launchers read (as <see cref="AddAsync"/> would write them) and tells whether Loadout
    /// Bay's entry is there, what adding it would do (the PS2BBL button it would take), or why it can't go in: settings
    /// Loadout Bay couldn't read, HOSDMenu's menu on a PSBBN Definitive disk, a card or stick launcher that starts nothing
    /// from the hard disk, PS2BBL's buttons all taken, a multi-install memory card, or another place the guard never
    /// changes. Writes nothing. Whether Loadout Bay itself is on the hard disk isn't part of it.
    /// </summary>
    public static async Task<BayEntryPlan> PlanAsync(LoadoutBayClient bay, BayConsoleInfo info, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        if (info.ConfigUnparsed)
        {
            return new BayEntryPlan(BayEntryState.CantAdd, [], CouldntReadSettings(info));
        }

        if (BayEntryPath(info) is not { } bayPath)
        {
            return new BayEntryPlan(BayEntryState.CantAdd, [], "Loadout Bay didn't find OPL's partition on the PS2's hard disk.");
        }

        var spots = new List<BayEntrySpot>();
        foreach (var (launcher, name) in EffectiveFiles(info))
        {
            spots.Add(await SpotAsync(bay, info, launcher, name, bayPath, cancellationToken).ConfigureAwait(false));
        }

        if (spots.FirstOrDefault(spot => spot.Blocks) is { } blocked)
        {
            return new BayEntryPlan(BayEntryState.CantAdd, spots, blocked.Problem);
        }

        var targets = spots.Where(spot => spot.Problem.Length == 0).ToList();
        if (targets.Count == 0)
        {
            var why = spots.FirstOrDefault()?.Problem
                ?? (info.Launchers.Any(launcher => launcher.Kind == OsdmbrKind)
                    ? "Your PS2 starts from the hard disk with OSDMenu's start-up, as PSBBN sets it up, and that has no menu Loadout can add to."
                    : string.Empty);
            return new BayEntryPlan(BayEntryState.CantAdd, spots, why);
        }

        return new BayEntryPlan(targets.All(spot => spot.HasEntry) ? BayEntryState.InMenu : BayEntryState.CanAdd, spots, string.Empty);
    }

    // The Loadout Bay a launcher's settings start already: the one in OPL's partition, else one in a partition OPL left, whose name it gives, where its file is
    // still there. A second item beside that would start another copy, and is not what is missing. Null for none.
    private static async Task<(string Path, string? From)?> StartedAsync(
        LoadoutBayClient bay, BayConsoleInfo info, string kind, string text, string bayPath, CancellationToken cancellationToken)
    {
        if (HasBayEntry(kind, text, bayPath))
        {
            return (bayPath, null);
        }

        foreach (var left in info.OplLeft)
        {
            var then = info with { OplPartition = left.Name };
            if (BayEntryPath(then) is not { } path || !HasBayEntry(kind, text, path))
            {
                continue;
            }

            try
            {
                if (await BayIsOnHardDiskAsync(bay, then, cancellationToken).ConfigureAwait(false))
                {
                    return (path, left.Name);
                }
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                // A partition that doesn't open starts nothing.
            }
        }

        return null;
    }

    // One file's entry: there, addable, or kept from it, and why.
    private static async Task<BayEntrySpot> SpotAsync(
        LoadoutBayClient bay, BayConsoleInfo info, BayLauncher launcher, string name, string bayPath, CancellationToken cancellationToken)
    {
        string text;
        try
        {
            text = Encoding.Latin1.GetString(await WholeFile.ReadAsync(bay, launcher.ConfigPath, cancellationToken).ConfigureAwait(false));
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, false, null, CouldntRead(name), Blocks: true);
        }

        if (await StartedAsync(bay, info, launcher.Kind, text, bayPath, cancellationToken).ConfigureAwait(false) is { } there)
        {
            return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, true, KeyOf(launcher.Kind, text, there.Path), string.Empty, false) { From = there.From };
        }

        if (IsPsbbnMenu(info, launcher))
        {
            return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, false, null, PsbbnMenu, false);
        }

        var onHardDisk = OnHardDisk(launcher);
        if (AddBayEntry(launcher.Kind, launcher.ConfigPath, text, bayPath) is not { } added)
        {
            var problem = launcher.Kind == FuntunaKind
                ? "FunTuna can't start programs from the hard disk, so its menu can't start Loadout Bay."
                : !onHardDisk && !NamesHardDisk(text)
                ? name + " " + Place(launcher.ConfigPath) + " starts nothing from the hard disk, so Loadout can't be sure it could start Loadout Bay."
                : launcher.Kind == Ps2bblKind
                    ? "PS2BBL's keys " + string.Join(", ", Ps2bblKeys[..^1]) + " and " + Ps2bblKeys[^1] + " all start other programs already."
                    : name + "'s settings " + Place(launcher.ConfigPath) + " have no free place for Loadout Bay.";
            return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, false, null, problem, false);
        }

        var key = launcher.Kind == Ps2bblKind ? KeyOf(launcher.Kind, added.Text, bayPath) : null;
        if (OnMultiInstallCard(info, launcher.ConfigPath))
        {
            return new BayEntrySpot(
                name, launcher.Kind, launcher.ConfigPath, false, key,
                MenuTexts.MultiInstallCard(MultiInstallCardName(launcher.ConfigPath)),
                Blocks: true);
        }

        try
        {
            var (pathClass, reason) = await bay.ClassifyPathAsync(launcher.ConfigPath, cancellationToken).ConfigureAwait(false);
            if (pathClass == BayPathClass.Never)
            {
                return new BayEntrySpot(
                    name, launcher.Kind, launcher.ConfigPath, false, key,
                    reason.Length > 0 ? reason : "Loadout Bay never changes " + name + "'s settings " + Place(launcher.ConfigPath) + ".",
                    Blocks: true);
            }
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, false, key, CouldntRead(name), Blocks: true);
        }

        return new BayEntrySpot(name, launcher.Kind, launcher.ConfigPath, false, key, string.Empty, false);
    }

    private static string CouldntRead(string? launcher) =>
        "Loadout couldn't read " + (launcher ?? "the launcher") + "'s settings, so it leaves them as they are.";

    /// <summary>
    /// Why nothing changes in the launchers' settings when Loadout Bay couldn't read them (<see cref="BayConsoleInfo.ConfigUnparsed"/>):
    /// "Loadout couldn't read Free HDBoot's settings, so it leaves them as they are.", or "…the settings your PS2 starts
    /// with…" with several launchers.
    /// </summary>
    internal static string CouldntReadSettings(BayConsoleInfo info)
    {
        var names = info.Launchers.Select(launcher => LauncherName(launcher.Kind, launcher.ConfigPath)).Distinct().ToList();
        return names is [{ } one] ? CouldntRead(one) : "Loadout couldn't read the settings your PS2 starts with, so it leaves them as they are.";
    }

    /// <summary>
    /// True for HOSDMenu's menu on a PSBBN Definitive disk (APA-Jail): PSBBN's installer deletes and writes again every
    /// item of it at each sync from the PC, so Loadout leaves it as it is.
    /// </summary>
    internal static bool IsPsbbnMenu(BayConsoleInfo info, BayLauncher launcher) =>
        info.ApaJail && LauncherName(launcher.Kind, launcher.ConfigPath) == "HOSDMenu";

    /// <summary>
    /// True for a settings file on a memory card that holds a FreeMcBoot multi-install, as its records
    /// (SYS-CONF/FMCBUINST.dat or uninstall.dat) show: the guard keeps its settings as they are.
    /// </summary>
    internal static bool OnMultiInstallCard(BayConsoleInfo info, string configPath)
    {
        var card = configPath.Length > 4 && configPath.StartsWith("mc", StringComparison.OrdinalIgnoreCase) && configPath[3] == ':'
            ? configPath[..4]
            : null;
        return card is not null && info.Markers.Any(marker =>
            marker.StartsWith(card + "/SYS-CONF/", StringComparison.OrdinalIgnoreCase)
            && (marker.EndsWith("/FMCBUINST.dat", StringComparison.OrdinalIgnoreCase) || marker.EndsWith("/uninstall.dat", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The memory card a file <see cref="OnMultiInstallCard"/> finds is on, in a sentence: "memory card 1".</summary>
    internal static string MultiInstallCardName(string configPath) =>
        configPath.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? "memory card 2" : "memory card 1";

    private static BayEntryResult Refused(string reason) => new(false, false, [], reason);

    private static bool OnHardDisk(BayLauncher launcher) => launcher.ConfigPath.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase);

    // PS2BBL's keys that start a program: LK_<button>_E<n>, any n.
    private static bool IsButtonKey(string key, string button) =>
        key.StartsWith("LK_" + button + "_E", StringComparison.OrdinalIgnoreCase)
        && key.Length > 5 + button.Length && key[(5 + button.Length)..].All(char.IsAsciiDigit);

    // How the user starts Loadout Bay from settings that have its entry.
    private static string WhereOf(string kind, string text, string bayPath) =>
        kind == FmcbKind ? "Loadout Bay in the menu"
        : KeyOf(kind, text, bayPath) is { } button ? "hold " + button + " while the PS2 starts"
        : string.Empty;

    // PS2BBL's button whose LK_<button>_E<n> starts Loadout Bay, such as L2; null for a menu or none.
    private static string? KeyOf(string kind, string text, string bayPath)
    {
        if (kind != Ps2bblKind)
        {
            return null;
        }

        foreach (var (key, value) in Pairs(text))
        {
            if (key.StartsWith("LK_", StringComparison.OrdinalIgnoreCase) && SamePath(value, bayPath))
            {
                return key.Split('_')[1].ToUpperInvariant();
            }
        }

        return null;
    }

    // The settings files the launchers read, each with its launcher's name. A launcher reads one of its files, and
    // the others are shadowed, so they are never written:
    // - PS2BBL reads only the first it finds of mc?:/BOOT/CONFIG.INI, hdd0:__sysconf/PS2BBL/CONFIG.INI,
    //   mass0:/PS2BBL/CONFIG.INI, mc1:/SYS-CONF/PS2BBL.INI, mc0:/SYS-CONF/PS2BBL.INI (its source's order; the two
    //   BOOT/CONFIG.INI files rank the same). PS2BBL 1.2.0 reads mc1:/PS2BBL/CONFIG.INI and mc0:/PS2BBL/CONFIG.INI in
    //   the place of a card's SYS-CONF/PS2BBL.INI, so each ranks with that card's: which version a card has decides,
    //   and both count. A BOOT/CONFIG.INI is read only when PS2BBL runs from its folder, and Loadout can't tell, so it
    //   and the first file after it both count; a file below those, or at another path, is never written.
    // - Free HDBoot reads only the first it finds of mass0:/FREEHDB.CNF, hdd0:__sysconf/FMCB/FREEHDB.CNF,
    //   mc0:/SYS-CONF/FREEHDB.CNF, mc1:/SYS-CONF/FREEHDB.CNF (its default file's and R3CONFIGURATOR's order; its
    //   loader's source isn't public).
    // - FreeMcBoot, OSDMenu and FunTuna each read their own file (FREEMCB.CNF, OSDMENU.CNF, FUNTUNA.CNF). Where one has a
    //   file on the stick and on a card, which one a version reads first isn't settled (FMCB 1.8 reads the stick's
    //   first, unconfirmed for 1.9x), so all of them count: the conservative reading. FunTuna's menu is FreeMcBoot 1.8's,
    //   and it can't start anything from the hard disk, so it never takes Loadout Bay's entry.
    // OSDMBR.CNF takes no entry.
    internal static IEnumerable<(BayLauncher Launcher, string Name)> EffectiveFiles(BayConsoleInfo info)
    {
        foreach (var launcher in info.Launchers)
        {
            if ((launcher.Kind is FmcbKind or Ps2bblKind or FuntunaKind) && IsRead(info, launcher)
                && LauncherName(launcher.Kind, launcher.ConfigPath) is { } name)
            {
                yield return (launcher, name);
            }
        }
    }

    /// <summary>
    /// False for a PS2BBL or Free HDBoot settings file that its launcher doesn't read, as another one comes before it
    /// (see <see cref="EffectiveFiles"/>), or that is at a path PS2BBL doesn't read; true for every other launcher's file.
    /// </summary>
    internal static bool IsRead(BayConsoleInfo info, BayLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(launcher);
        if (IsFreeHdboot(launcher))
        {
            // Only the first Free HDBoot finds.
            var first = info.Launchers.Where(IsFreeHdboot).Select(other => FreeHdbootRank(other.ConfigPath)).Min();
            return FreeHdbootRank(launcher.ConfigPath) == first;
        }

        if (launcher.Kind != Ps2bblKind)
        {
            return true;
        }

        // A BOOT/CONFIG.INI is read when PS2BBL runs from its folder, else the first file after it is, and Loadout can
        // not tell which: both count.
        var next = info.Launchers
            .Where(other => other.Kind == Ps2bblKind)
            .Select(other => Ps2bblRank(other.ConfigPath))
            .Where(rank => rank > 0)
            .Select(rank => rank!.Value)
            .DefaultIfEmpty(int.MaxValue)
            .Min();
        return Ps2bblRank(launcher.ConfigPath) is { } rank && (rank == 0 || rank == next);
    }

    /// <summary>
    /// PS2BBL's order of its files (see <see cref="EffectiveFiles"/>): 0 for a memory card's <c>BOOT/CONFIG.INI</c>, then
    /// the hard disk's, the USB stick's, memory card 2's and memory card 1's; null for a path PS2BBL doesn't read.
    /// </summary>
    internal static int? Ps2bblRank(string path) => path.ToUpperInvariant() switch
    {
        "MC0:/BOOT/CONFIG.INI" or "MC1:/BOOT/CONFIG.INI" => 0,
        "HDD0:__SYSCONF/PS2BBL/CONFIG.INI" => 1,
        "MASS0:/PS2BBL/CONFIG.INI" => 2,
        "MC1:/SYS-CONF/PS2BBL.INI" or "MC1:/PS2BBL/CONFIG.INI" => 3,
        "MC0:/SYS-CONF/PS2BBL.INI" or "MC0:/PS2BBL/CONFIG.INI" => 4,
        _ => null,
    };

    private static bool IsFreeHdboot(BayLauncher launcher) =>
        launcher.Kind == FmcbKind && FileName(launcher.ConfigPath).Equals("FREEHDB.CNF", StringComparison.OrdinalIgnoreCase);

    /// <summary>Free HDBoot's order of its files: the USB stick, the hard disk, memory card 1, memory card 2; a file at another place after them all.</summary>
    internal static int FreeHdbootRank(string path) => path.ToUpperInvariant() switch
    {
        "MASS0:/FREEHDB.CNF" => 0,
        "HDD0:__SYSCONF/FMCB/FREEHDB.CNF" => 1,
        "MC0:/SYS-CONF/FREEHDB.CNF" => 2,
        "MC1:/SYS-CONF/FREEHDB.CNF" => 3,
        _ => 4,
    };

    // Whether two paths a launcher's settings hold are one file: the device in any case; the rest as the hard disk tells names
    // apart, and in any case off it.
    private static bool SamePath(string value, string path)
    {
        var device = path.IndexOf(':', StringComparison.Ordinal) + 1;
        return string.Equals(value, path, StringComparison.OrdinalIgnoreCase)
            && (!OnHardDiskPath(path) || value.AsSpan(device).SequenceEqual(path.AsSpan(device)));
    }

    private static bool OnHardDiskPath(string path) => path.StartsWith("hdd", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> BayIsOnHardDiskAsync(LoadoutBayClient bay, BayConsoleInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var files = await bay.ListPathAsync(PsApps.AppsFolder(info) + "/" + PsApps.LoadoutBayFolder, cancellationToken).ConfigureAwait(false);
            return files.Any(file => !file.IsFolder && string.Equals(file.Name, "loadout-bay.elf", StringComparison.Ordinal));
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return false;
        }
    }

    private static bool NamesHardDisk(string text) =>
        Pairs(text).Any(pair => pair.Value.Contains("hdd0:", StringComparison.OrdinalIgnoreCase));

    // The settings' key = value lines: blank lines, # and ; comments and lines without = left out.
    private static IEnumerable<(string Key, string Value)> Pairs(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                yield return (line[..equals].TrimEnd(), line[(equals + 1)..].TrimStart());
            }
        }
    }

    // The n of name_OSDSYS_ITEM_n and path<k>_OSDSYS_ITEM_n, else null.
    private static int? ItemNumber(string key)
    {
        const string Marker = "_OSDSYS_ITEM_";
        var at = key.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
        if (at <= 0 || !int.TryParse(key[(at + Marker.Length)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        var head = key[..at];
        return head.Equals("name", StringComparison.OrdinalIgnoreCase) || IsPathHead(head) ? n : null;
    }

    private static bool IsPathHead(string head) =>
        head.StartsWith("path", StringComparison.OrdinalIgnoreCase) && head.Length > 4 && head[4..].All(char.IsAsciiDigit);

    private static bool IsItemPath(string key)
    {
        const string Marker = "_OSDSYS_ITEM_";
        var at = key.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
        return at > 0 && IsPathHead(key[..at]);
    }
}
