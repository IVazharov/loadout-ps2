using System.Globalization;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.Bay;

/// <summary>What Loadout says as it puts Loadout Bay on a USB stick: the links to it, the dialog's lines, what went wrong, and the result.</summary>
public static class BayStickTexts
{
    /// <summary>The link on Installed Games' card.</summary>
    public const string Link = "Put Loadout Bay on a USB stick…";

    /// <summary>The dialog's title, and what a screen reader says for the links to it.</summary>
    public const string Title = "Put Loadout Bay on a USB stick";

    public const string LinkTip = "Copies loadout-bay.elf, which comes with Loadout, to a USB stick in this PC. Nothing on the stick is erased.";

    /// <summary>The link in Settings, beside the label "Loadout Bay".</summary>
    public const string SettingsLink = "Put on a USB stick…";

    public const string SettingsNote = "For a PS2 that doesn't have Loadout Bay yet. Later versions reach it over the network.";

    public const string Intro = "One small file is copied. Nothing on the stick is erased.";

    /// <summary>The dialog's last line, for somebody who needs no Loadout Bay at all.</summary>
    public const string WhoNeedsIt =
        "Loadout Bay is for a PS2 with a network adapter and a hard disk inside. Without them you don't need it: Cancel, then pick the stick on Installed Games, at GAMES ON.";

    public const string Anyway = "Copy it anyway: I have a newer wLaunchELF";

    /// <summary>The button, before "to E:".</summary>
    public const string Copy = "Copy";

    public const string Copying = "Copying…";

    internal const string NoStick = "No USB stick in this PC";

    internal const string PlugOneIn = "Plug one in and it shows here. An SD card in a card reader works too.";

    internal const string ChooseOne = "Choose the stick that goes into the PS2.";

    internal const string NotFormatted = "Windows can't read this stick: it is new, damaged, or another system wrote it. Use another stick.";

    internal static string HasOne =>
        "It has a loadout-bay.elf already. If that is another version, this one (" + ProductInfo.Version + ") takes its place, and the old one stays as loadout-bay.elf.bak.";

    internal static string InUse(DriveTarget drive) => "Loadout is using " + InstallTarget.NameOf(drive) + ". Copy once that is done.";

    internal static string CantRead(DriveTarget drive) => "The PS2 can't read this " + Thing(drive) + ": it is " + drive.FileSystem + ". Use another stick.";

    internal static string WriteProtected(DriveTarget drive) => InstallTarget.NameOf(drive) + " is write-protected. " + Switch;

    internal static string NoRoom(DriveTarget drive, long elfBytes) =>
        InstallTarget.NameOf(drive) + " has " + Size(drive.FreeBytes) + " free, and Loadout Bay needs " + Size(elfBytes) + ". Delete something from it, or use another stick.";

    internal static string ExFat(DriveTarget drive, int games) =>
        "The PS2 may show this " + Thing(drive) + " as empty: it is exFAT, and the wLaunchELF that comes with FreeMcBoot and Free HDBoot can't read that. "
        + (games == 0 ? "Use another stick: up to 32 GB they are usually FAT32."
            : "It holds " + (games == 1 ? "1 game" : games.ToString(CultureInfo.InvariantCulture) + " games") + ", so use another stick.");

    /// <summary>A drive's second line in the list.</summary>
    internal static string Detail(DriveTarget drive) => drive.FileSystem.Length == 0 ? "Not formatted"
        : !BayStick.IsFat(drive) && !BayStick.IsExFat(drive) ? drive.FileSystem + ": the PS2 can't read it"
        : drive.FileSystem + " · " + Size(drive.FreeBytes) + " free of " + Size(drive.TotalBytes)
            + (drive.IsFixedDisk ? " · hard disk" : drive.Kind == DriveKind.SdCard ? " · SD card" : string.Empty);

    /// <summary>The USB hard disks that aren't in the list, and why, a line for each; empty for none.</summary>
    internal static string NotListed(IEnumerable<DriveTarget> disks) => string.Join(
        "\n",
        disks.Select(disk => "Not listed: " + InstallTarget.NameOf(disk) + (disk.FileSystem.Length == 0 ? ". It isn't formatted."
            : ". It is " + disk.FileSystem + ", which the PS2 " + (BayStick.IsExFat(disk) ? "may not show." : "can't read."))));

    /// <summary>What the dialog says of a copy that failed, in the note's place.</summary>
    public static string Failure(DriveTarget drive, BayStickResult result, long elfBytes)
    {
        ArgumentNullException.ThrowIfNull(result);
        var name = InstallTarget.NameOf(drive);
        return result.Outcome switch
        {
            BayStickOutcome.WriteProtected => name + " is write-protected, so nothing was copied. " + Switch,
            BayStickOutcome.PulledOut => name + " was pulled out before the copy was done. Plug it in again, then press Copy.",
            BayStickOutcome.Full => "There isn't room on " + name + ": Loadout Bay needs " + Size(elfBytes) + ". Nothing was changed.",
            BayStickOutcome.NotKept => name + " didn't keep the file as it was written. The stick may be worn out: use another one.",
            _ => "Loadout couldn't copy to " + name + ": " + result.Why + " Nothing on it was changed.",
        };
    }

    /// <summary>The line of Logs for a copy, whichever way it went; Windows' own words with a failure.</summary>
    public static string LogLine(DriveTarget drive, BayStickResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var name = InstallTarget.NameOf(drive);
        return result.Outcome switch
        {
            BayStickOutcome.Copied => "Loadout Bay " + ProductInfo.Version + " was copied to " + name + ".",
            BayStickOutcome.Already => "Loadout Bay " + ProductInfo.Version + " is already on " + name + ".",
            BayStickOutcome.Cancelled => "The copy of Loadout Bay to " + name + " was cancelled.",
            _ => "Loadout Bay wasn't copied to " + name + ": " + (result.Outcome switch
            {
                BayStickOutcome.WriteProtected => "it is write-protected.",
                BayStickOutcome.PulledOut => "it was pulled out.",
                BayStickOutcome.Full => "there isn't room.",
                BayStickOutcome.NotKept => "it didn't read back as it was written.",
                _ => string.Empty,
            } + " " + result.Why).Trim(),
        };
    }

    /// <summary>The result's headline.</summary>
    /// <param name="already">The file was there already, the same.</param>
    public static string Done(DriveTarget drive, bool already) => "Loadout Bay is " + (already ? "already on " : "on ") + InstallTarget.NameOf(drive);

    /// <summary>The line under it: the stick can go, unless Loadout itself runs from it.</summary>
    public static string TakeOut(DriveTarget drive, bool runsHere) => runsHere ? RunsHere(drive) : InstallTarget.TakeOut(drive);

    /// <summary>The same line once Windows has ejected it.</summary>
    public static string CanComeOut(DriveTarget drive) => "The " + Thing(drive) + " is ejected: take it out, and go on with the steps below.";

    /// <summary>The same line once it was pulled out: what comes next is in the card's steps under it.</summary>
    public static string IsOut(DriveTarget drive) => "The " + Thing(drive) + " is out. Go on with the steps below.";

    /// <summary>The result in Settings, where no card says what comes next.</summary>
    public static string SettingsDone(DriveTarget drive, bool already, bool runsHere) =>
        Done(drive, already) + ". "
        + (runsHere ? RunsHere(drive) + " " : "Press Eject " + drive.Letter + ", ")
        + (runsHere ? drive.Kind == DriveKind.SdCard ? "Put" : "Plug" : drive.Kind == DriveKind.SdCard ? "put" : "plug")
        + (drive.Kind == DriveKind.SdCard ? " the card in a USB card reader, plug that into the PS2" : " it into the PS2")
        + ", start wLaunchELF there, and open FileBrowser, then mass:, then loadout-bay.elf. Circle opens."
        + (BayStick.IsExFat(drive) ? " " + MassIsEmpty : string.Empty)
        + " When the TV says \"Ready for the PC\", press Connect on Installed Games.";

    /// <summary>What to do on the PS2, once Loadout Bay is on <paramref name="on"/>, as wLaunchELF's own screens name it.</summary>
    internal static IReadOnlyList<BayStep> Steps(BayOnStick on) =>
    [
        new("1.", on.On == BayStickThing.Card
            ? "Put the card in a USB card reader, plug that into the PS2 and turn the PS2 on."
            : "Plug the " + Word(on.On) + " into the PS2 and turn the PS2 on."),
        new("2.", "Start wLaunchELF (the PS2's menu may call it LaunchELF or uLaunchELF). Open FileBrowser, then mass:, then loadout-bay.elf. Circle opens."
            + (on.ExFat ? "\n" + MassIsEmpty : string.Empty)),
        new("3.", "When the TV says \"Ready for the PC\", press Connect here."),
    ];

    private const string MassIsEmpty = "Is mass: empty? Then your wLaunchELF can't read exFAT: use a FAT32 stick.";

    private const string Switch = "Slide the small switch on its side if it has one, or use another stick.";

    private static string RunsHere(DriveTarget drive) => "Loadout runs from this " + Thing(drive) + ": close Loadout before you take it out.";

    internal static string Thing(DriveTarget drive) => Word(BayOnStick.ThingOf(drive));

    private static string Word(BayStickThing thing) => thing switch { BayStickThing.Card => "card", BayStickThing.Disk => "disk", _ => "stick" };

    // As the target picker shows sizes, GB to a tenth.
    private static string Size(long bytes) => bytes >= 1L << 30
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.#} MB");
}

/// <summary>What Loadout Bay was put on, as its texts call it.</summary>
public enum BayStickThing
{
    Stick,
    Card,
    Disk,
}

/// <summary>One of the card's steps: its number and its text.</summary>
public sealed record BayStep(string Number, string Text);

/// <summary>
/// That Loadout Bay was put on a stick, a card or a disk, for the card's steps, which stay until a PS2 has connected. Loadout keeps it between starts
/// (<see cref="Kept"/>).
/// </summary>
/// <param name="ExFat">Copied to exFAT all the same, which an older wLaunchELF shows as empty.</param>
public sealed record BayOnStick(BayStickThing On, bool ExFat)
{
    /// <summary>The key it is kept under among the window's values.</summary>
    public const string Key = "bay.stick";

    private const string ExFatWord = " exFAT";

    public static BayOnStick Of(DriveTarget drive) => new(ThingOf(drive), BayStick.IsExFat(drive));

    internal static BayStickThing ThingOf(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return drive.Kind == DriveKind.SdCard ? BayStickThing.Card : drive.IsFixedDisk ? BayStickThing.Disk : BayStickThing.Stick;
    }

    public string Kept => On + (ExFat ? ExFatWord : string.Empty);

    /// <summary>What was kept; null for nothing, and for what another version kept.</summary>
    public static BayOnStick? Read(string? kept)
    {
        var exFat = kept?.EndsWith(ExFatWord, StringComparison.Ordinal) == true;
        return Enum.TryParse<BayStickThing>(exFat ? kept![..^ExFatWord.Length] : kept, out var on) && Enum.IsDefined(on) ? new BayOnStick(on, exFat) : null;
    }
}
