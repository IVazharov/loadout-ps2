using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;
using static Loadout.Apps.LauncherNames;

namespace Loadout.Cards;

/// <summary>How a save row of the Memory cards tab stands (<see cref="CardRules.Lock"/>).</summary>
public enum SaveLockKind
{
    /// <summary>An ordinary save.</summary>
    None,

    /// <summary>A never-write part: Loadout never changes, moves or deletes it; it is backed up with the card.</summary>
    Locked,

    /// <summary>A folder another tab of PS2 Setup owns: Back up and Copy to… work, Delete… is off.</summary>
    OtherTab,
}

/// <summary>
/// A save row's lock: its kind, the row's second line (empty for an ordinary save), SAVE DETAILS' reason in full, and why
/// Delete… is off for a folder another tab owns (null otherwise).
/// </summary>
public sealed record SaveLock(SaveLockKind Kind, string Line2, string Details, string? DeleteOff);

/// <summary>
/// Whether Format… may format a card: the reason it is refused (null when it may), and the question's items for what
/// formatting takes that isn't a save ("Your System Configuration · 5 KB · …", a menu item that won't start any more).
/// </summary>
public sealed record FormatVerdict(string? Refusal, IReadOnlyList<string> ExtraItems)
{
    /// <summary>
    /// True where a program is on the card and no start-up menu is in sight: nothing told whether that program is used, as the memory card with the menu may
    /// be out. The question says so.
    /// </summary>
    public bool MenuMayBeOut { get; init; }
}

/// <summary>Whose a card's top folder is (<see cref="CardRules.OwnerOf"/>).</summary>
internal enum CardFolderOwner
{
    /// <summary>Nobody's: the Files tab changes it as any folder.</summary>
    None,
    Save,
    OplSettings,
    StartupMenu,

    /// <summary>What starts the PS2, or the PS2's own: Loadout never changes it.</summary>
    Locked,
}

/// <summary>What the Files tab may do with a card's top folder or root file (<see cref="CardRules.ForFiles"/>).</summary>
public enum CardFilesRule
{
    /// <summary>
    /// Copied to this PC only, with everything in it: a save, which the Memory cards tab changes, keeping a backup, or a folder
    /// another tab or a launcher owns.
    /// </summary>
    CopyToPcOnly,

    /// <summary>A file or folder like any other, as the Files tab designs it.</summary>
    AsFiles,
}

/// <summary>
/// The one set of rules for every card type (the design's "Never-write parts, and what else the tab leaves alone"): which
/// rows are locked or owned by another tab, what is left out of a copy to a card, when Format… is refused, and what the
/// Files tab may do. They mirror Loadout Bay's guard, so a refusal is known before anything is sent; Loadout Bay still
/// refuses on its own whatever the PC sends. A card's names are judged in any case and without the dots and spaces they
/// end in, as the guard judges them (<see cref="NameIs"/>).
/// </summary>
public static class CardRules
{
    /// <summary>
    /// Whether the ordinary saves of a FreeMcBoot multi-install may be changed: true since
    /// the multi-install gate passed in PCSX2, FreeMcBoot's folders staying locked by these rules and
    /// by Loadout Bay's guard. False would make such a card only read again.
    /// </summary>
    public const bool MultiInstallWritable = true;

    private const string OplFolder = "OPL";

    private const string Kept = ", so Loadout never changes, moves or deletes it. It's copied to this PC with the card.";

    private const string LeftOutMark = CardTexts.LeftOutMark;

    // Why a part that starts the PS2, or the PS2's own data, never goes on a card.
    private const string NeverOnCard = "Loadout never puts files that start the PS2 on a card";

    private const string ClearSaves = " To clear its saves, select them and choose Delete….";

    private const string StartupFiles = "Loadout never formats a card that starts the PS2, and its start-up files are on this one." + ClearSaves;

    private const string DvdPlayer = "Loadout never formats a card the PS2 starts a program from, and the PS2's DVD player update is on this one." + ClearSaves;

    private const string Unread = "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.";

    private const string Pcsx2Running = CardTexts.Pcsx2Running;

    private const string OplSettings = "OPL keeps its settings in this folder. The OPL's settings tab changes them.";

    private static readonly SaveLock Unlocked = new(SaveLockKind.None, string.Empty, string.Empty, null);

    /// <summary>
    /// What a launcher may start or load, by its name (Loadout Bay's guard.c, may_start): a program, a KELF (PS2BBL's
    /// <c>$RUNKELF:</c>, HDD-OSD's <c>OSDSYS_A.XLF</c>) or a driver. While a launcher's settings couldn't be read, Loadout
    /// Bay asks first for each, so it refuses one in a new save on a memory card.
    /// </summary>
    internal static readonly string[] ProgramKinds = ["*.ELF", "*.KELF", "*.XLF", "*.IRX"];

    // The folders the guard never lets change on any card (guard.c's card_fixed_never), and the folders Core locks whole
    // for their drivers: never put on a card.
    private static readonly string[] NeverWrite =
        ["B?EXEC-SYSTEM", "B?EXEC-DVDPLAYER", "B?DATA-SYSTEM", "SYS-CONF", "PS2BBL", "OPENTUNA", "FORTUNA", "BXEXEC-OPENTUNA", "BXEXEC-FUNTUNA"];

    // What stops a card's format, as Loadout Bay's paths.c format_stops has it, row by row in its order: the folder the
    // name is in ("" for the card's root), the name ('?' any one character, a leading '*' any start), and what the refusal
    // names. The first row a card holds gives the refusal, a launcher's own files before the folders several use.
    private static readonly (string Folder, string Name, Stop Stop, string? Launcher)[] Stops =
    [
        ("SYS-CONF", "FREEMCB.CNF", Stop.Launcher, FreeMcBoot),
        ("SYS-CONF", "*.dat", Stop.Launcher, FreeMcBoot),
        ("SYS-CONF", "OSDMENU.CNF", Stop.Launcher, OsdMenu),
        ("SYS-CONF", "osdsys.bin", Stop.Launcher, OsdMenu),
        ("SYS-CONF", "PS2BBL.INI", Stop.Launcher, Ps2bbl),
        (string.Empty, "PS2BBL.INI", Stop.Launcher, Ps2bbl),
        (string.Empty, "PS2BBL", Stop.Launcher, Ps2bbl),
        ("BOOT", "CONFIG.INI", Stop.Launcher, Ps2bbl),
        ("BOOT", "FUNTUNA.CNF", Stop.Launcher, FunTuna),
        (string.Empty, "BXEXEC-FUNTUNA", Stop.Launcher, FunTuna),
        (string.Empty, "OPENTUNA", Stop.Launcher, OpenTuna),
        (string.Empty, "BXEXEC-OPENTUNA", Stop.Launcher, OpenTuna),
        (string.Empty, "FORTUNA", Stop.Launcher, FortuNa),
        ("SYS-CONF", "FREEHDB.CNF", Stop.StartupFiles, null),
        ("SYS-CONF", "*.IRX", Stop.Launcher, FreeMcBoot),
        ("SYS-CONF", "*.ELF", Stop.Launcher, FreeMcBoot),
        (string.Empty, "B?EXEC-DVDPLAYER", Stop.DvdPlayer, null),
        (string.Empty, "B?EXEC-SYSTEM", Stop.SystemUpdate, null),
    ];

    // The launchers a format refusal names by name; any other is "its start-up files".
    private static readonly string[] Named = [FreeMcBoot, Ps2bbl, OsdMenu, OpenTuna, FunTuna, FortuNa];

    private enum Stop
    {
        // A launcher's own file: "…and <launcher> is on this one."
        Launcher,

        // "…and its start-up files are on this one."
        StartupFiles,

        // The PS2's DVD player update.
        DvdPlayer,

        // A system-update folder: the launcher found on the card, else its start-up files.
        SystemUpdate,
    }

    /// <summary>
    /// The lock of a top folder of <paramref name="card"/>: <see cref="SaveLockKind.Locked"/> for the design's "LOCKED" rows
    /// (the never-write list: every <c>B?EXEC-SYSTEM</c>, <c>B?EXEC-DVDPLAYER</c> and <c>B?DATA-SYSTEM</c>,
    /// <c>SYS-CONF</c>, <c>OPENTUNA</c>, <c>BXEXEC-OPENTUNA</c>, <c>FORTUNA</c>, <c>BXEXEC-FUNTUNA</c>, <c>PS2BBL</c>, an
    /// icon exploit's <c>BOOT</c>, OpenTuna's <c>APPS</c>, on a multi-install every <c>B?EXEC-*</c> with <c>BOOT</c> and
    /// <c>APPS</c>, whose clusters FreeMcBoot's installer shares, a folder a launcher loads a driver from, and on a card
    /// image, which has no Start-up menu tab, a folder holding a launcher's settings file); else
    /// <see cref="SaveLockKind.OtherTab"/> for OPL's <c>OPL</c> folder on a memory card in the PS2, a folder holding a file
    /// a launcher starts, and on a memory card in the PS2 a folder holding a launcher's settings file
    /// (<see cref="CardFacts.LauncherSettings"/>), which the Start-up menu tab changes; else, for a folder the guard never
    /// lets change (<see cref="CardFacts.GuardNever"/>), locked with the guard's reason; else none.
    /// </summary>
    public static SaveLock Lock(CardFacts card, string folder)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(folder);
        return Locked(card, folder)
            ?? OtherTab(card, folder)
            ?? (card.GuardNever.TryGetValue(folder, out var reason) ? Locked(reason, reason.TrimEnd('.')) : Unlocked);
    }

    /// <summary>
    /// The text that follows a save's shown name when it is left out of a copy to <paramref name="target"/> (named in a
    /// sentence as <paramref name="targetName"/>, "memory card 1"), or null when it goes: a locked part, onto any card;
    /// OPL's <c>OPL</c> folder onto a memory card in the PS2; a folder holding a file a launcher starts, a driver it loads or
    /// its settings on the target, or one locked there; one named as a file at the target's root (on a FreeMcBoot
    /// multi-install also in another case or with dots or spaces after it); onto PCSX2's folder card, a save whose names it
    /// can't hold (<see cref="Pcsx2FolderCard.CantHold"/>, by the saves on it); and onto a memory card in the PS2
    /// (<paramref name="targetIsRealCard"/>, which must agree with the target's kind), a save or a file of it whose name
    /// Loadout Bay can't write (<see cref="CardCanName"/>), and a program or driver while Loadout Bay couldn't read a
    /// launcher's settings.
    /// </summary>
    public static string? LeftOut(CardFacts target, string targetName, string folder, IReadOnlyList<string> files, bool targetIsRealCard)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targetName);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(files);
        if (targetIsRealCard != (target.Kind == CardKind.Ps2Slot))
        {
            throw new ArgumentException("A target is a memory card in the PS2 exactly when its facts are of one.", nameof(targetIsRealCard));
        }

        if (NeverWrite.Any(name => NameIs(folder, name)))
        {
            return LeftOutMark + NeverOnCard;
        }

        if (target.Kind == CardKind.Ps2Slot && folder == OplFolder)
        {
            return LeftOutMark + "OPL's settings on the PS2's memory cards are set on the OPL's settings tab";
        }

        if (Launched(target, folder) is { } launched)
        {
            return LeftOutMark + Starter(target, launched) + " starts " + FileName(launched) + " from this folder on " + targetName;
        }

        if (target.LockedPaths.FirstOrDefault(path => InFolder(path, folder)) is { } driver)
        {
            return LeftOutMark + "A launcher loads " + FileName(driver) + " from this folder on " + targetName;
        }

        if (Settings(target, folder) is { } settings)
        {
            return target.Kind == CardKind.Ps2Slot
                ? LeftOutMark + settings + "'s settings on " + targetName + " are set on the Start-up menu tab"
                : LeftOutMark + "Loadout never changes a launcher's settings on a card";
        }

        if (Lock(target, folder).Kind == SaveLockKind.Locked)
        {
            return LeftOutMark + "it's locked on " + targetName;
        }

        // A file at the card's root of that name: the card's driver (McChange) and the PS2's take no folder of the same name, and
        // on a multi-install none of it in another case or with dots or spaces after it, so the save is left out here, not the
        // whole job refused at the write.
        if (target.RootFiles.Any(file => target.MultiInstall ? SameName(folder, file) : file == folder))
        {
            return LeftOutMark + targetName + " has a file, not a save, with that name";
        }

        if (target.Kind == CardKind.Pcsx2Folder && Pcsx2FolderCard.CantHold(folder, files, target.TopFolders.Keys) is { } cantHold)
        {
            return LeftOutMark + cantHold;
        }

        if (!targetIsRealCard)
        {
            return null;
        }

        if (!CardCanName(folder))
        {
            return LeftOutMark + "Loadout Bay can't write a save named " + BayWire.NameText(folder);
        }

        if (files.FirstOrDefault(file => !CardCanName(file)) is { } unnamed)
        {
            return LeftOutMark + "Loadout Bay can't write its file " + BayWire.NameText(unnamed);
        }

        return target.ConfigUnparsed && files.Any(file => ProgramKinds.Any(kind => NameIs(file, kind)))
            ? LeftOutMark + "Loadout couldn't read a launcher's settings, so it puts no program on a memory card"
            : null;
    }

    /// <summary>
    /// The text that follows a save's shown name when it is left out of a copy from a backup on this PC (Backups on this PC,
    /// a whole-card backup), or null when it goes: a part a memory card in the PS2 locks by its folder's name alone (the PS2's
    /// and the launchers' own folders: every <c>B?EXEC-*</c>, <c>B?DATA-SYSTEM</c>, <c>SYS-CONF</c>, <c>PS2BBL</c>,
    /// OpenTuna's, FortuNa's and FunTuna's, and <c>BOOT</c> and <c>APPS</c> as a FreeMcBoot multi-install has them), which the
    /// design's Backups on this PC copies nowhere, as no card is there to tell otherwise; and one locked on
    /// <paramref name="backup"/>, a whole-card backup's own facts.
    /// </summary>
    public static string? LeftOutOfBackup(string folder, CardFacts? backup = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var anyPs2Card = new CardFacts(
            CardKind.Ps2Slot,
            0,
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [folder] = [] },
            [],
            [],
            [],
            [],
            MultiInstall: true);
        return Locked(anyPs2Card, folder) is not null || (backup is not null && Lock(backup, folder).Kind == SaveLockKind.Locked)
            ? LeftOutMark + NeverOnCard
            : null;
    }

    /// <summary>
    /// Whether <paramref name="card"/> may be formatted, by the design's refusal rule and everything Loadout Bay's own rule
    /// (paths.c's paths_card_format_rule) refuses, so CARD_FORMAT never refuses a format that looked allowed: PCSX2 running;
    /// for a card that isn't formatted (<paramref name="unformatted"/>) only what the PS2's setup found on its slot and a
    /// launcher's settings read there; a card whose folders can't be listed
    /// (<paramref name="unlistable"/>); each start-up file, in any case and with dots or spaces after its name, the first
    /// in Loadout Bay's order naming the refusal; a multi-install; on a memory card in the PS2 (with <paramref name="ps2"/>),
    /// what the setup found on it (Loadout Bay's markers), a launcher's settings file on it, a driver a launcher loads from it
    /// (on any card), and a format that would take Loadout Bay's last way to start (<see cref="BayWays.Erasing"/>). Allowed,
    /// its items name the PS2's play history with its size, the menu items whose files go with it, and OPL's settings.
    /// Throws <see cref="ArgumentException"/> for a memory card in the PS2 without its slot or the PS2's setup.
    /// </summary>
    public static FormatVerdict Format(CardFacts card, SetupSnapshot? ps2, bool unformatted, bool unlistable, bool pcsx2Running)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Kind == CardKind.Ps2Slot && (ps2 is null || card.Slot is not (0 or 1)))
        {
            throw new ArgumentException("A memory card in the PS2 is judged with its slot and the PS2's setup.", nameof(ps2));
        }

        if (pcsx2Running)
        {
            return Refused(Pcsx2Running);
        }

        var setup = card.Kind == CardKind.Ps2Slot ? ps2 : null;
        if (unformatted)
        {
            // An unformatted card holds nothing the PS2 could start, so no way to start Loadout Bay goes with it, also where OPL is started from either card
            // (mc?:); but what the setup found on its slot comes first, and a launcher's settings read there say the card then was another.
            return setup is not null && SetupFinds(card, setup, settingsThere: false) is { } found
                ? Refused(found)
                : new FormatVerdict(null, []);
        }

        if (unlistable)
        {
            return Refused(Unread);
        }

        var refusal = FirstStop(card)
            ?? (card.MultiInstall ? Starts(FreeMcBoot) : null)
            ?? (setup is null ? null : SetupFinds(card, setup, settingsThere: true))
            ?? (card.LockedPaths.Any(path => There(card, path)) ? StartupFiles : null)
            ?? (setup is null ? null : Erase(setup, card.Slot!.Value));
        return refusal is not null ? Refused(refusal)
            : new FormatVerdict(null, Extras(card, setup))
            {
                MenuMayBeOut = setup is not null && !StartupMenus.AnyInSight(setup)
                    && card.TopFolders.Values.SelectMany(files => files).Concat(card.RootFiles).Any(file => file.EndsWith(".ELF", StringComparison.OrdinalIgnoreCase)),
            };
    }

    /// <summary>
    /// The one rule the Files tab uses for a card's top level: only copied to this PC are a
    /// save (a folder holding <c>icon.sys</c>) and a folder with a lock (<see cref="Lock"/>: OPL's <c>OPL</c>, a never-write
    /// part, one a launcher starts or loads a file from or keeps its settings in, one the guard never lets change); any other
    /// folder, and a file at the card's root, works as Files designs it. A folder the facts don't know is judged as an empty
    /// one of that name: list one that is there first.
    /// </summary>
    public static CardFilesRule ForFiles(CardFacts card, string topFolder) =>
        NotAdded(card, topFolder) is null ? CardFilesRule.AsFiles : CardFilesRule.CopyToPcOnly;

    /// <summary>
    /// Why the Files tab puts nothing in a card's top folder, by <see cref="ForFiles"/>' rule, as a sentence; null where it
    /// may, and for a file at the card's root.
    /// </summary>
    internal static string? NotAdded(CardFacts card, string topFolder) => NotChanged(card, topFolder, "Saves are added on the Memory cards tab.");

    /// <summary>The same for what the Files tab deletes or renames of a card's top folder, itself or in it.</summary>
    internal static string? NotDeleted(CardFacts card, string topFolder) =>
        NotChanged(card, topFolder, "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.");

    /// <summary>Whose a card's top folder is, by the same rule: what the Files tab's note on it sends to.</summary>
    internal static CardFolderOwner OwnerOf(CardFacts card, string topFolder) =>
        NotDeleted(card, topFolder) is null ? CardFolderOwner.None : Lock(card, topFolder).Kind switch
        {
            SaveLockKind.None => CardFolderOwner.Save,
            SaveLockKind.OtherTab => topFolder == OplFolder ? CardFolderOwner.OplSettings : CardFolderOwner.StartupMenu,
            _ => CardFolderOwner.Locked,
        };

    private static string? NotChanged(CardFacts card, string topFolder, string ofASave)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(topFolder);
        var files = card.TopFolders.GetValueOrDefault(topFolder);
        if (files is null && card.RootFiles.Contains(topFolder, StringComparer.Ordinal))
        {
            return null;
        }

        // A lock first: FreeMcBoot's SYS-CONF has an icon.sys too, and isn't changed on the Memory cards tab either.
        return Lock(card, topFolder) is { Kind: not SaveLockKind.None } owned
            ? owned.DeleteOff ?? owned.Details.Replace(Kept, ", so Loadout leaves it as it is.", StringComparison.Ordinal)
            : files?.Any(file => NameIs(file, "icon.sys")) == true ? ofASave
            : null;
    }

    /// <summary>
    /// True for a name (its bytes one character each) Loadout Bay writes on a memory card: 1 to 31 bytes, and a path
    /// <see cref="BayWire.IsPath"/> takes on a card in its escaped form, so the rule can't drift from Loadout Bay's: none of
    /// <c>? * " &lt; &gt; | \</c> or <c>/</c>, no byte below 0x20, not "." or "..", nor a name of nothing but dots and
    /// spaces; one ending in a dot or a space, or holding a <c>:</c>, is written as given.
    /// </summary>
    public static bool CardCanName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length is > 0 and <= McLayout.MostNameBytes
            && !name.Any(character => character > (char)0xFF)
            && BayWire.IsPath("mc0:/" + BayWire.EscapeName(name));
    }

    /// <summary>
    /// True for one of FreeMcBoot's folders on a multi-install card, as Loadout Bay's guard names them and in any
    /// spelling (<see cref="NameIs"/>): every <c>B?EXEC-*</c>, <c>B?DATA-SYSTEM</c>, <c>SYS-CONF</c>, <c>BOOT</c> and
    /// <c>APPS</c>.
    /// </summary>
    internal static bool IsFreeMcBoots(string folder) =>
        IsExecFolder(folder) || NameIs(folder, "B?DATA-SYSTEM") || NameIs(folder, "SYS-CONF") || NameIs(folder, "BOOT") || NameIs(folder, "APPS");

    /// <summary>
    /// True for two names a card's guard takes for one: the same without the dots and spaces they end in, in any case of their
    /// ASCII letters.
    /// </summary>
    internal static bool SameName(string name, string other)
    {
        var (first, second) = (Bare(name), Bare(other));
        return first.Length == second.Length && first.Zip(second).All(pair => Lower(pair.First) == Lower(pair.Second));
    }

    /// <summary>
    /// Whether a name on a card is <paramref name="pattern"/>, as Loadout Bay's paths.c format_name_is judges it: without the
    /// dots and spaces it ends in (unless it is nothing else), in any case of its ASCII letters, a '?' in the pattern any
    /// one character, and a pattern starting with '*' any name that ends in the rest.
    /// </summary>
    internal static bool NameIs(string name, string pattern)
    {
        var bare = Bare(name);
        if (pattern.StartsWith('*'))
        {
            var suffix = pattern[1..];
            return bare.Length >= suffix.Length && Matches(bare[^suffix.Length..], suffix);
        }

        return bare.Length == pattern.Length && Matches(bare, pattern);
    }

    // Core's own locked rows, or null.
    private static SaveLock? Locked(CardFacts card, string folder)
    {
        if (NameIs(folder, "B?EXEC-SYSTEM"))
        {
            return card.Launchers.FirstOrDefault(launcher => launcher is FreeMcBoot or Ps2bbl or OsdMenu) is { } launcher
                ? Locked(launcher + ", which starts the PS2", launcher + " starts the PS2 from this card")
                : Locked("Starts the PS2", "It starts the PS2 from this card");
        }

        if (NameIs(folder, "B?EXEC-DVDPLAYER"))
        {
            return Locked("The PS2's DVD player update", "The PS2 starts its DVD player update from this folder");
        }

        if (NameIs(folder, "B?DATA-SYSTEM"))
        {
            return Locked("The PS2's own data, such as the games it played", "The PS2 keeps its own data in this folder, such as the games it played");
        }

        if (NameIs(folder, "SYS-CONF"))
        {
            var launcher = SysConfLauncher(card);
            return Locked(
                launcher + "'s settings" + (card.MultiInstall ? string.Empty : " · the Start-up menu tab changes them"),
                launcher + " keeps its settings and drivers in this folder");
        }

        if (NameIs(folder, "OPENTUNA") || NameIs(folder, "BXEXEC-OPENTUNA") || NameIs(folder, "FORTUNA") || NameIs(folder, "BXEXEC-FUNTUNA"))
        {
            var launcher = NameIs(folder, "FORTUNA") ? FortuNa : NameIs(folder, "BXEXEC-FUNTUNA") ? FunTuna : OpenTuna;
            return Locked(launcher + ", which starts the PS2", launcher + " starts the PS2 from this card");
        }

        if (NameIs(folder, "PS2BBL"))
        {
            return Locked("PS2BBL's settings and drivers", "PS2BBL keeps its settings and drivers in this folder");
        }

        // FreeMcBoot's installer writes these whole on a multi-install, their files sharing clusters (T9-E).
        if (card.MultiInstall && (NameIs(folder, "BOOT") || NameIs(folder, "APPS") || IsExecFolder(folder)))
        {
            return Locked("Installed with FreeMcBoot, for several PS2 models", "FreeMcBoot's installer put this folder on the card for several PS2 models");
        }

        // Without the program's file name.
        if (NameIs(folder, "BOOT") && Exploit(card) is { } exploit)
        {
            var starts = exploit == ThePs2 ? ThePs2 + " starts" : exploit + " starts the PS2";
            return Locked(starts + " from it", starts + " from this folder");
        }

        if (NameIs(folder, "APPS") && HasFolder(card, "OPENTUNA"))
        {
            return Locked("OpenTuna's apps", "OpenTuna starts its apps from this folder");
        }

        if (card.LockedPaths.Any(path => InFolder(path, folder)))
        {
            return Locked("The PS2 needs it to start", "The PS2 needs this folder to start");
        }

        // A launcher's settings on a card image, which has no Start-up menu tab to change them.
        return card.Kind != CardKind.Ps2Slot && Settings(card, folder) is { } settings
            ? Locked(settings + "'s settings", settings + " reads its settings from this folder")
            : null;
    }

    private static SaveLock Locked(string line2, string reason) => new(SaveLockKind.Locked, line2, reason + Kept, null);

    // A folder another tab of PS2 Setup owns, or null: OPL's settings on a memory card in the PS2, a folder holding a file a
    // launcher starts (taken out of its menu on the Start-up menu tab, for a memory card in the PS2), and on a memory card
    // in the PS2 a folder holding a launcher's settings, which the Start-up menu tab changes.
    private static SaveLock? OtherTab(CardFacts card, string folder)
    {
        if (card.Kind == CardKind.Ps2Slot && folder == OplFolder)
        {
            return new SaveLock(SaveLockKind.OtherTab, "OPL's settings", OplSettings, OplSettings);
        }

        if (Launched(card, folder) is { } launched)
        {
            var starts = Starter(card, launched) + " starts " + FileName(launched);
            var off = starts + " from this folder." + (card.Kind == CardKind.Ps2Slot ? " Take it out of the menu on the Start-up menu tab first." : string.Empty);
            return new SaveLock(SaveLockKind.OtherTab, starts + " from it", off, off);
        }

        if (card.Kind == CardKind.Ps2Slot && Settings(card, folder) is { } settings)
        {
            var off = settings + " keeps its settings in this folder. The Start-up menu tab changes them.";
            return new SaveLock(SaveLockKind.OtherTab, settings + "'s settings", off, off);
        }

        return null;
    }

    // The first file in a folder that a launcher on the card's PS2 (or, on an image, its own launcher) starts.
    private static string? Launched(CardFacts card, string folder) =>
        card.LaunchPaths.FirstOrDefault(path => path.Contains('/', StringComparison.Ordinal) && InFolder(path, folder));

    // The launcher whose settings file a folder holds ("PS2BBL", or "A launcher"), or null for none.
    private static string? Settings(CardFacts card, string folder) =>
        card.LauncherSettings.Where(pair => InFolder(pair.Key, folder)).Select(pair => pair.Value).FirstOrDefault();

    // What starts a file a launcher starts: "FreeMcBoot's menu", PS2BBL (by its buttons), or "A launcher" when Loadout
    // can't tell which.
    private static string Starter(CardFacts card, string launched) => card.LaunchedBy.GetValueOrDefault(launched) switch
    {
        null => "A launcher",
        Ps2bbl => Ps2bbl,
        var launcher => launcher + "'s menu",
    };

    // The launcher whose settings and drivers SYS-CONF holds: a multi-install's FreeMcBoot, else by the settings file in
    // it, FreeMcBoot's when there is none.
    private static string SysConfLauncher(CardFacts card)
    {
        bool Holds(string name) => card.TopFolders.Any(pair => NameIs(pair.Key, "SYS-CONF") && pair.Value.Any(file => NameIs(file, name)));
        return card.MultiInstall || Holds("FREEMCB.CNF") ? FreeMcBoot
            : Holds("OSDMENU.CNF") || Holds("osdsys.bin") ? OsdMenu
            : Holds("PS2BBL.INI") ? Ps2bbl
            : FreeMcBoot;
    }

    // The icon exploit on a card that starts BOOT/BOOT.ELF (Loadout Bay's setup.c: the original OpenTuna's OPENTUNA,
    // BXEXEC-OPENTUNA, FORTUNA, BXEXEC-FUNTUNA, and ProtoPwn's OSBROWS in BIEXEC-SYSTEM), by its name; null for none.
    private static string? Exploit(CardFacts card) =>
        HasFolder(card, "OPENTUNA") || HasFolder(card, "BXEXEC-OPENTUNA") ? OpenTuna
        : HasFolder(card, "FORTUNA") ? FortuNa
        : HasFolder(card, "BXEXEC-FUNTUNA") ? FunTuna
        : card.TopFolders.Any(pair => NameIs(pair.Key, "BIEXEC-SYSTEM") && pair.Value.Any(file => NameIs(file, "OSBROWS"))) ? ThePs2
        : null;

    // The exploit that is the PS2's own system update.
    private const string ThePs2 = "The PS2";

    private static bool HasFolder(CardFacts card, string pattern) => card.TopFolders.Keys.Any(folder => NameIs(folder, pattern));

    // B?EXEC-* : a folder the BIOS starts something from, of any region; "BXEXEC-" itself too, as the card's check (McCheck) and
    // Loadout Bay's guard take it.
    private static bool IsExecFolder(string folder)
    {
        var bare = Bare(folder);
        return bare.Length >= 7 && Lower(bare[0]) == 'b' && Matches(bare[2..7], "EXEC-");
    }

    // A path relative to a card's root that is in the top folder, judged as NameIs judges a card's names.
    private static bool InFolder(string path, string folder)
    {
        var slash = path.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && string.Equals(Bare(path[..slash]), Bare(folder), StringComparison.OrdinalIgnoreCase);
    }

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    // The first of Loadout Bay's format_stops the card holds, as its refusal; null for none.
    private static string? FirstStop(CardFacts card)
    {
        foreach (var (folder, name, stop, launcher) in Stops)
        {
            var holds = folder.Length == 0
                ? card.TopFolders.Keys.Concat(card.RootFiles).Any(each => NameIs(each, name))
                : card.TopFolders.Any(pair => NameIs(pair.Key, folder) && pair.Value.Any(file => NameIs(file, name)));
            if (!holds)
            {
                continue;
            }

            return stop switch
            {
                Stop.Launcher => Starts(launcher!),
                Stop.DvdPlayer => DvdPlayer,
                Stop.SystemUpdate when card.Launchers.FirstOrDefault(each => each is FreeMcBoot or Ps2bbl or OsdMenu) is { } found => Starts(found),
                _ => StartupFiles,
            };
        }

        return null;
    }

    // What the PS2's setup found on the card's slot: a multi-install's record (FreeMcBoot), any other of Loadout Bay's
    // markers there (a system update, an icon exploit, the original OpenTuna, ProtoPwn's file), and a launcher's settings
    // file read there, on the card (settingsThere) or, for a card that isn't formatted, at all.
    private static string? SetupFinds(CardFacts card, SetupSnapshot ps2, bool settingsThere)
    {
        var device = card.Slot == 0 ? "mc0:/" : "mc1:/";
        var markers = ps2.Info.Markers.Where(marker => marker.StartsWith(device, StringComparison.OrdinalIgnoreCase)).ToList();
        if (markers.Exists(IsMultiInstallRecord))
        {
            return Starts(FreeMcBoot);
        }

        if (markers.Count > 0)
        {
            return StartupFiles;
        }

        var settings = ps2.Info.Launchers.FirstOrDefault(launcher => launcher.ConfigPath.StartsWith(device, StringComparison.OrdinalIgnoreCase)
            && (!settingsThere || There(card, launcher.ConfigPath[device.Length..])));
        return settings is null ? null
            : LauncherConfigs.LauncherName(settings.Kind, settings.ConfigPath) is { } name && Named.Contains(name) ? Starts(name)
            : StartupFiles;
    }

    // Loadout Bay's last way to start, taken by the format: the refusal naming the way (a launcher's, else OPL itself on the
    // card, else OPL's settings there), else null.
    private static string? Erase(SetupSnapshot ps2, int slot)
    {
        var erase = BayWays.Erasing(ps2, slot);
        if (!erase.Refused)
        {
            return null;
        }

        var way = erase.Gone.Select(label => label.EndsWith(BayWays.NotSure, StringComparison.Ordinal) ? label[..^BayWays.NotSure.Length] : label)
            .FirstOrDefault(label => label != BayWays.OplsApps);
        return way is not null
            ? "Loadout Bay could no longer be started: " + way + (way.EndsWith("buttons", StringComparison.Ordinal) ? " start" : " starts") + " it from this card."
            : erase.OplOnCard
                ? "Loadout Bay could no longer be started: what starts it is on this card."
                : "Loadout Bay could no longer be started: OPL reads its settings from this card.";
    }

    // Whether a file, relative to the card's root, is on it: at the root, or in a top folder whose files are listed; one
    // deeper counts as there while its top folder is.
    private static bool There(CardFacts card, string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        if (parts.Length == 1)
        {
            return card.RootFiles.Concat(card.TopFolders.Keys).Any(name => NameIs(name, parts[0]));
        }

        return card.TopFolders.Any(pair => string.Equals(Bare(pair.Key), Bare(parts[0]), StringComparison.OrdinalIgnoreCase)
            && (parts.Length > 2 || pair.Value.Any(file => string.Equals(Bare(file), Bare(parts[1]), StringComparison.OrdinalIgnoreCase))));
    }

    // The items of an allowed format's question for what isn't a save: the PS2's play history with its size; on a memory
    // card in the PS2, each menu item whose every path is on this card, one of them there, and OPL's settings folder.
    private static List<string> Extras(CardFacts card, SetupSnapshot? ps2)
    {
        var items = new List<string>();
        foreach (var folder in card.TopFolders.Keys.Where(folder => NameIs(folder, "B?DATA-SYSTEM")))
        {
            var size = card.FolderKb.TryGetValue(folder, out var kb) ? " · " + CardTexts.Kb(kb) : string.Empty;
            items.Add("Your System Configuration" + size + " · the PS2 makes it again when it plays a game");
        }

        if (card.Kind != CardKind.Ps2Slot)
        {
            return items;
        }

        if (ps2 is not null)
        {
            var device = card.Slot == 0 ? "mc0:" : "mc1:";
            IEnumerable<string> Here(string value) =>
                MenuTargets.GuardTargets(value).OfType<string>().Where(target => target.StartsWith(device, StringComparison.OrdinalIgnoreCase)).Select(target => target[device.Length..]);
            foreach (var menu in StartupMenus.Of(ps2).Menus.Where(menu => !menu.IsButtons && menu.Menu is not null))
            {
                items.AddRange(menu.Menu!.Items
                    .Where(item => !item.IsSeparator && item.Paths.Count > 0
                        && item.Paths.All(path => Here(path).Any())
                        && item.Paths.Any(path => Here(path).Any(file => There(card, file))))
                    .Select(item => menu.Launcher + "'s menu item \"" + Plain(item.Name) + "\" won't start any more."));
            }
        }

        if (card.TopFolders.ContainsKey(OplFolder))
        {
            items.Add("OPL then reads its settings from the hard disk, or uses its own.");
        }

        return [.. items.Distinct(StringComparer.Ordinal)];
    }

    // A menu item's name as a person reads it: its control bytes (OSDSYS's colours) left out.
    private static string Plain(string name) => string.Concat(name.Where(character => !char.IsControl(character))).Trim();

    private static FormatVerdict Refused(string reason) => new(reason, []);

    // "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. …"
    private static string Starts(string launcher) =>
        "Loadout never formats a card that starts the PS2, and " + launcher + " is on this one." + ClearSaves;

    // A card's name without the dots and spaces it ends in (Loadout Bay's guard_bare_length), unless it is nothing else.
    private static string Bare(string name)
    {
        var end = name.Length;
        while (end > 0 && name[end - 1] is '.' or ' ')
        {
            end--;
        }

        return end > 0 ? name[..end] : name;
    }

    // A name against a pattern of the same length: its ASCII letters in any case, '?' any one character.
    private static bool Matches(string name, string pattern)
    {
        for (var at = 0; at < pattern.Length; at++)
        {
            if (pattern[at] != '?' && Lower(name[at]) != Lower(pattern[at]))
            {
                return false;
            }
        }

        return true;
    }

    // As C's tolower: ASCII letters only.
    private static char Lower(char character) => character is >= 'A' and <= 'Z' ? (char)(character + ('a' - 'A')) : character;
}
