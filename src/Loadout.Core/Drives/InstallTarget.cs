using Loadout.Bay;

namespace Loadout.Drives;

/// <summary>
/// Where an install goes, as it was when the person started it: the PS2 at an address, or a drive with how the PS2 reads it. An
/// install that waits for its turn keeps it, whatever the target picker shows by then.
/// </summary>
public sealed record InstallTarget
{
    private InstallTarget(DriveTarget? drive, DriveSetup? setup, string host)
    {
        Drive = drive;
        Setup = setup;
        Host = host;
    }

    /// <summary>The drive, or null for the PS2.</summary>
    public DriveTarget? Drive { get; private init; }

    /// <summary>How the PS2 reads the drive; null for the PS2, and for a drive nobody has said it of.</summary>
    public DriveSetup? Setup { get; private init; }

    /// <summary>The PS2's address as it was; empty when none was set.</summary>
    public string Host { get; }

    /// <summary>
    /// The PS2 whose list was shown then, which the install goes to and no other (<see cref="ListedPs2.CheckAsync"/>); null for a drive, and
    /// where no PS2 with a key was shown at this address: then it goes to whichever PS2 answers there, or, where Loadout knows several, only to
    /// one that gives no key either.
    /// </summary>
    public ListedPs2? Listed { get; private init; }

    /// <summary>For a drive set up for NHDDL: it isn't on the drive, or the Neutrino it starts games with isn't, so there is nothing to open there yet.</summary>
    public bool LacksNhddl { get; init; }

    /// <summary>The same with <see cref="LacksNhddl"/> as the drive is now.</summary>
    public InstallTarget AsItIsNow() => this is { Drive: { } drive, Setup: { } setup } ? this with { LacksNhddl = NhddlOffer.IsMissingOn(drive.Root, setup) } : this;

    /// <summary>"the PS2", or the drive's name and letter.</summary>
    public string Where => Drive is { } drive ? NameOf(drive) : "the PS2";

    /// <summary>The short form for markers: "PS2", or the drive's letter.</summary>
    public string Marker => Drive?.Letter ?? "PS2";

    /// <summary>
    /// The PS2 at an address; <paramref name="listed"/> is the PS2 shown now, kept where it was read at that address and has a key. Where Loadout
    /// knows several PS2s (<paramref name="several"/>) and none of them is known to be at that address, as one typed since the last Connect,
    /// the install goes to none it would have to guess: a Connect comes first.
    /// </summary>
    public static InstallTarget Ps2(string host, ListedPs2? listed = null, bool several = false)
    {
        ArgumentNullException.ThrowIfNull(host);

        // Its artwork and settings go by OPL's folders, as they are listed on its own connection: into the partition OPL uses then, also where
        // Loadout moved OPL while it waited. Only a memory card asked about before goes by that question's read (MemoryCardRequest.Ps2).
        var there = listed is { ConsoleKey.Length: > 0 } && string.Equals(listed.Host.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase) ? listed.WithoutOpl() : null;
        return new(null, null, host) { Listed = there ?? (several ? ListedPs2.WithoutOpl(host, null) : null) };
    }

    public static InstallTarget On(DriveTarget drive, DriveSetup? setup) => new(drive ?? throw new ArgumentNullException(nameof(drive)), setup, string.Empty);

    /// <summary>A drive's name and letter, as every page says it.</summary>
    public static string NameOf(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return drive.Name + " (" + drive.Letter + ")";
    }

    /// <summary>Whether this is that drive, as it was formatted then.</summary>
    public bool Is(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return Drive?.Key == drive.Key;
    }

    /// <summary>
    /// The target as its turn comes: the PS2 as it is, or the drive as it is plugged in now, with its room and setup of now; else why
    /// nothing is installed. A drive that isn't there any more, or has another letter or was formatted since, isn't it any more: the install
    /// never goes anywhere else.
    /// </summary>
    /// <param name="plugged">The drives plugged in now.</param>
    /// <param name="setup">How the PS2 reads a drive now, or null when that isn't known.</param>
    public (InstallTarget? Target, string? Gone) Now(IEnumerable<DriveTarget> plugged, Func<DriveTarget, DriveSetup?> setup)
    {
        ArgumentNullException.ThrowIfNull(plugged);
        ArgumentNullException.ThrowIfNull(setup);
        if (Drive is not { } was)
        {
            return (this, null);
        }

        if (plugged.FirstOrDefault(drive => drive.Key == was.Key && string.Equals(drive.Root, was.Root, StringComparison.OrdinalIgnoreCase)) is not { } now)
        {
            // Prepared for the PS2 or formatted meanwhile, it is another drive to Windows, plugged in all the same.
            return (null, plugged.Any(drive => string.Equals(drive.Root, was.Root, StringComparison.OrdinalIgnoreCase))
                ? Where + " was prepared or changed since, so start it again"
                : Where + " is no longer there");
        }

        if (now.Problem is { } problem)
        {
            return (null, Where + " can't be used: " + problem.TrimEnd('.'));
        }

        return (setup(now) ?? Setup) is { } reads
            ? (this with { Drive = now, Setup = reads }, null)
            : (null, "how the PS2 reads " + Where + " isn't set: pick it on the Install page first");
    }

    /// <summary>
    /// What to do with the drive once an install has ended: Eject, then it comes out; or, while something else writes to it or another install
    /// waits for it, that it has to stay in.
    /// </summary>
    public string Done(bool stillWritten) =>
        stillWritten ? "Done, but leave " + Where + " in: Loadout isn't finished with it yet." : TakeOut(Drive!);

    /// <summary>The one advice there is about a drive Loadout has written to: "Press Eject E:, then take the stick out."</summary>
    public static string TakeOut(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return "Press Eject " + drive.Letter + ", then take the " + BayStickTexts.Thing(drive) + " out.";
    }

    /// <summary>
    /// How to play the games just installed: on the PS2's hard disk, how to leave Loadout Bay (START asks whether to) and where OPL lists them;
    /// on a drive, how it gets out of this PC and into the PS2, and what starts them there. A drive for NHDDL alone that has none
    /// (<see cref="LacksNhddl"/>) gets it first.
    /// </summary>
    /// <param name="getNhddl">Where that is done, as the page has it.</param>
    public string HowToPlay(int games, string getNhddl = GetNhddlAbove) => Drive is not { } drive
        ? "To play: press START on the PS2 to leave Loadout Bay, then open OPL. " + (games == 1 ? "The game is" : "The games are") + " in its hard disk list."
        : LacksNhddl && Setup?.Loader == DriveLoader.Nhddl ? "Before you eject it: " + getNhddl + ", unless your PS2 has them already."
        : "To play: press Eject " + drive.Letter + ", " + IntoThePs2(drive) + ", then open "
            + Setup?.Loader switch { DriveLoader.Nhddl => "NHDDL", DriveLoader.Both when !LacksNhddl => "OPL or NHDDL", _ => "OPL" } + ".";

    /// <summary>Where Install has NHDDL for a drive: over the result.</summary>
    public const string GetNhddlAbove = "Get NHDDL and Neutrino… above";

    /// <summary>Where another page's result sends for it.</summary>
    public const string GetNhddlOnInstall = "on Install, Get NHDDL and Neutrino…";

    // A card goes into the PS2's USB port in a reader, which "plug the card" wouldn't be.
    private string IntoThePs2(DriveTarget drive) =>
        Setup?.Device is not (null or DriveDevice.UsbPort) ? "put it in the PS2"
        : "plug " + (drive.Kind == DriveKind.SdCard ? "it" : "the " + BayStickTexts.Thing(drive)) + " into the PS2";

    /// <summary>
    /// What a finished install says under its headline: its own news, as of a game without a memory card, then <paramref name="play"/>, how to
    /// play. A drive's advice is said once: in how to play, or, where that is empty, by itself; one that has to stay in says so first, and
    /// nothing of playing.
    /// </summary>
    public string Finished(string news, string play, bool stillWritten = false) =>
        string.Join(" ", (Drive is null ? [news, play] : stillWritten ? new[] { Done(true), news } : [news, play.Length > 0 ? play : Done(false)]).Where(part => part.Length > 0));
}
