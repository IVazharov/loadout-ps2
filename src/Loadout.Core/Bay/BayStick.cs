using Loadout.Drives;

namespace Loadout.Bay;

/// <summary>What a look at a drive found that the note goes by: the size of the loadout-bay.elf there, null for none, and how many games an exFAT drive holds.</summary>
public sealed record BayStickLook(long? ElfBytes, int Games)
{
    /// <summary>Reads the drive, off the window: a slow one takes a while. What can't be read counts as not there.</summary>
    public static BayStickLook Of(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        long? elf = null;
        var games = 0;
        try
        {
            elf = new FileInfo(Path.Combine(drive.Root, BayUpgrade.HardDiskElfName)) is { Exists: true } file ? file.Length : null;
            games = BayStick.IsExFat(drive) ? DriveGameScanner.Scan(drive.Root).Count : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return new BayStickLook(elf, games);
    }
}

/// <summary>A drive in the dialog's list, with its two lines.</summary>
public sealed record BayStickRow(DriveTarget Drive, string Name, string Detail);

/// <summary>
/// What the dialog "Put Loadout Bay on a USB stick" shows: its list, the one chosen, the note under it (a headline or none, its text, and whether it
/// is a warning), the box for a newer wLaunchELF, whether Copy is on and what it says, and the disks that aren't in the list.
/// </summary>
public sealed record BayStickView(
    IReadOnlyList<BayStickRow> Rows, DriveTarget? Chosen, string Headline, string Note, bool Warns, bool OffersAnyway, bool CanCopy, string CopyLabel, string NotListed);

/// <summary>
/// The rules of "Put Loadout Bay on a USB stick…", over the drives plugged in: which of them are listed, which one is chosen, by itself or by the
/// person, what is said of it, and whether Copy is on. The dialog holds one of these and shows its <see cref="View"/>; each thing that happens gives
/// the next.
/// </summary>
public sealed record BayStick
{
    // A copy that failed: which drive, and what is said of it, until that drive is plugged in again or another one is chosen.
    private (DriveTarget Drive, string Words)? _failed;

    private BayStick(IReadOnlyList<DriveTarget> drives, long elfBytes)
    {
        Drives = drives;
        ElfBytes = elfBytes;
    }

    /// <summary>All drives plugged in, listed here or not.</summary>
    public IReadOnlyList<DriveTarget> Drives { get; private init; }

    /// <summary>The size of the file to copy.</summary>
    public long ElfBytes { get; }

    /// <summary>The drive the copy goes to; null for none yet.</summary>
    public DriveTarget? Chosen { get; private init; }

    /// <summary>True once the person chose, by a click or by pressing Copy: nothing else is chosen in its place then, also while it is unplugged.</summary>
    public bool ByHand { get; private init; }

    /// <summary>The box "Copy it anyway: I have a newer wLaunchELF", which an exFAT drive needs; off for each drive chosen.</summary>
    public bool Anyway { get; init; }

    /// <summary>The dialog as it opens.</summary>
    public static BayStick Open(IReadOnlyList<DriveTarget> drives, long elfBytes)
    {
        ArgumentNullException.ThrowIfNull(drives);
        var opened = new BayStick(drives, elfBytes);
        return opened with { Chosen = opened.ByItself(Listed(drives)) };
    }

    /// <summary>
    /// The drives as they are plugged in now. One that came is chosen, unless the person has chosen one that is still there; one that went is no
    /// longer.
    /// </summary>
    public BayStick Plugged(IReadOnlyList<DriveTarget> now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var listed = Listed(now);
        var came = listed.Where(drive => !drive.IsFixedDisk && !Drives.Any(before => IsSame(before, drive))).ToList();
        var stays = Chosen is { } chosen ? Now(chosen, listed) : null;
        var next = this with { Drives = now, _failed = _failed is { } failed && came.Any(drive => IsSame(drive, failed.Drive)) ? null : _failed };
        return ByHand && stays is not null ? next with { Chosen = stays }
            : came.Count > 0 ? next.Choose(came.Count == 1 ? came[0] : ByItself(came), byHand: false)
            : stays is not null ? next with { Chosen = stays }
            : next.Choose(ByHand ? null : ByItself(listed), ByHand);
    }

    /// <summary>The person chose a drive of the list.</summary>
    public BayStick Pick(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return Now(drive, Listed(Drives)) is { } listed ? Choose(listed, byHand: true) : this;
    }

    /// <summary>The person pressed Copy: that drive and no other, and what the last try said is over.</summary>
    public BayStick Pressed() => this with { ByHand = true, _failed = null };

    /// <summary>The copy to <paramref name="drive"/> failed, as <paramref name="words"/> say.</summary>
    public BayStick Failed(DriveTarget drive, string words) => this with { _failed = (drive, words) };

    /// <summary>What the dialog shows.</summary>
    /// <param name="busy">Whether Loadout writes to a drive, prepares or ejects it.</param>
    /// <param name="look">What a look at a drive found; null while there was none.</param>
    public BayStickView View(Func<DriveTarget, bool> busy, Func<DriveTarget, BayStickLook?> look)
    {
        ArgumentNullException.ThrowIfNull(busy);
        ArgumentNullException.ThrowIfNull(look);
        var rows = Listed(Drives).Select(drive => new BayStickRow(drive, InstallTarget.NameOf(drive), BayStickTexts.Detail(drive))).ToList();
        var notListed = BayStickTexts.NotListed(Drives.Where(drive => drive is { IsFixedDisk: true, Kind: DriveKind.Usb } && !IsFat(drive)).OrderBy(drive => drive.Root, StringComparer.OrdinalIgnoreCase));
        var found = Chosen is null ? null : look(Chosen);
        var note = Note(rows.Count, busy, found);
        var words = _failed is { } failed && (Chosen is null || IsSame(Chosen, failed.Drive)) ? new Said(failed.Words, Warns: true, note.Copies) : note;
        return new BayStickView(
            rows,
            Chosen,
            words.Headline,
            words.Text,
            words.Warns,
            OffersAnyway: Chosen is { } exFat && IsExFat(exFat),
            note.Copies,
            BayStickTexts.Copy + (Chosen is { } to ? " to " + to.Letter : string.Empty),
            notListed);
    }

    // The first that applies.
    private Said Note(int listed, Func<DriveTarget, bool> busy, BayStickLook? found) => Chosen switch
    {
        null when listed == 0 => new(BayStickTexts.PlugOneIn, Headline: BayStickTexts.NoStick),
        null => new(BayStickTexts.ChooseOne),
        { } drive when busy(drive) => new(BayStickTexts.InUse(drive)),
        { FileSystem.Length: 0 } => new(BayStickTexts.NotFormatted, Warns: true),
        { } drive when !IsFat(drive) && !IsExFat(drive) => new(BayStickTexts.CantRead(drive), Warns: true),
        { IsWriteProtected: true } drive => new(BayStickTexts.WriteProtected(drive), Warns: true),
        { } drive when !HasRoom(drive) && found?.ElfBytes != ElfBytes => new(BayStickTexts.NoRoom(drive, ElfBytes), Warns: true),
        { } drive when IsExFat(drive) => new(BayStickTexts.ExFat(drive, found?.Games ?? 0), Warns: true, Copies: Anyway),
        _ => new(found?.ElfBytes is null ? string.Empty : BayStickTexts.HasOne, Copies: true),
    };

    private BayStick Choose(DriveTarget? drive, bool byHand) => this with
    {
        Chosen = drive,
        ByHand = byHand,
        Anyway = Anyway && drive is not null && Chosen is { } before && IsSame(before, drive),
        _failed = drive is not null && _failed is { } failed && !IsSame(failed.Drive, drive) ? null : _failed,
    };

    // The only stick that can take the copy, else the only one there is; a hard disk never.
    private DriveTarget? ByItself(IReadOnlyList<DriveTarget> listed)
    {
        var sticks = listed.Where(drive => !drive.IsFixedDisk).ToList();
        return sticks.Where(drive => IsFat(drive) && !drive.IsWriteProtected && HasRoom(drive)).ToList() is [var one] ? one : sticks is [var only] ? only : null;
    }

    private bool HasRoom(DriveTarget drive) => drive.FreeBytes >= ElfBytes;

    /// <summary>
    /// The drives the dialog lists, by their letters: every stick and card, whatever its file system, then the USB hard disks the PS2 reads for sure.
    /// Another USB hard disk is somebody's backup: it can't be chosen. A disk built into the PC is in no list of Loadout's.
    /// </summary>
    public static IReadOnlyList<DriveTarget> Listed(IReadOnlyList<DriveTarget> drives)
    {
        ArgumentNullException.ThrowIfNull(drives);
        return
        [
            .. drives.Where(drive => !drive.IsFixedDisk || (drive.Kind == DriveKind.Usb && IsFat(drive)))
                .OrderBy(drive => drive.IsFixedDisk)
                .ThenBy(drive => drive.Root, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The chosen drive among those plugged in now, by its letter and the volume in it; null when it isn't there, another stick at its letter included.</summary>
    public static DriveTarget? Now(DriveTarget chosen, IReadOnlyList<DriveTarget> plugged)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(plugged);
        return plugged.FirstOrDefault(drive => IsSame(drive, chosen));
    }

    /// <summary>
    /// Whether wLaunchELF shows it for sure: every one reads FAT32, and FAT, as old sticks up to 2 GB have it. Not the small FAT volume a stick is
    /// left with where Prepare for PS2 was cut short, which is known by its size.
    /// </summary>
    public static bool IsFat(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return drive.FileSystem.ToUpperInvariant() is "FAT32" || (drive.FileSystem.ToUpperInvariant() is "FAT" && drive.TotalBytes != DiskLayout.StandInBytes);
    }

    /// <summary>Whether it is exFAT, which only a newer wLaunchELF shows.</summary>
    public static bool IsExFat(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return string.Equals(drive.FileSystem, "exFAT", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSame(DriveTarget one, DriveTarget other) =>
        one.Key == other.Key && string.Equals(one.Root, other.Root, StringComparison.OrdinalIgnoreCase);

    // The note, and whether Copy is on by it.
    private sealed record Said(string Text, bool Warns = false, bool Copies = false, string Headline = "");
}
